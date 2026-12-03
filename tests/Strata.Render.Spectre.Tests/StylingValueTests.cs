namespace Strata.Render.Spectre.Tests;

using global::Spectre.Console;
using global::Spectre.Console.Rendering;
using Strata.Core;
using Strata.Core.Properties;
using Strata.Css;
using Strata.Properties.Styling;

/// <summary>
/// Styling values and terminal output found wrong by the 2026-11 evaluation.
/// </summary>
public sealed class StylingValueTests
{
    [Theory]
    [InlineData("Red")]
    [InlineData("RED")]
    [InlineData("BrightCyan")]
    [InlineData("Transparent")]
    public void Named_colors_are_case_insensitive(string name)
    {
        var lower = ColorValue.Parse(name.ToLowerInvariant().AsSpan());
        ColorValue.Parse(name.AsSpan()).Should().Be(lower);
    }

    [Theory]
    [InlineData("purple", 128, 0, 128)]
    [InlineData("orange", 255, 165, 0)]
    [InlineData("silver", 192, 192, 192)]
    [InlineData("rebeccapurple", 102, 51, 153)]
    [InlineData("LightSkyBlue", 135, 206, 250)]
    public void Css_named_colors_are_recognised(string name, int r, int g, int b)
        => ColorValue.Parse(name.AsSpan()).Should().Be(new ColorValue((byte)r, (byte)g, (byte)b));

    [Fact]
    public void Ansi_names_keep_their_ansi_values()
    {
        // The 16 ANSI names are Strata's terminal palette, not CSS's: red is ANSI red.
        ColorValue.Parse("red".AsSpan()).Should().Be(ColorValue.Ansi(1));
        ColorValue.Parse("white".AsSpan()).Should().Be(ColorValue.Ansi(7));
        ColorValue.Ansi(1).Should().BeEquivalentTo(new { R = 170, G = 0, B = 0, A = 255 });
        ColorValue.Ansi(7).Should().BeEquivalentTo(new { R = 170, G = 170, B = 170, A = 255 });
    }

    [Fact]
    public void Hyphenated_bright_names_are_accepted()
        => ColorValue.Parse("bright-red".AsSpan()).Should().Be(ColorValue.Parse("brightred".AsSpan()));

    [Theory]
    [InlineData("font-weight", "700", "bold")]
    [InlineData("font-weight", "400", "normal")]
    [InlineData("font-weight", "bolder", "bold")]
    [InlineData("font-weight", "BOLD", "bold")]
    [InlineData("text-decoration", "line-through", "strikethrough")]
    [InlineData("text-decoration", "UNDERLINE", "underline")]
    public void Css_spellings_map_to_the_canonical_keyword(string property, string value, string expected)
    {
        var registry = StylingProperties.CreateRegistry();
        registry.TryGet(property, out var descriptor).Should().BeTrue();
        descriptor!.Parse(value.AsSpan()).Should().Be(new EnumValue(expected));
    }

    [Fact]
    public void Invalid_value_drops_only_that_declaration()
    {
        var root = new Leaf("A", "x");
        var registry = StylingProperties.CreateRegistry();
        var sheet = new CssStylesheetParser(new CssSelectorLanguage(), registry)
            .Parse("A { color: red; color: notacolor; } B { color: blue; }").Stylesheet;
        new Cascade(registry).Compute(root, sheet)
            .GetComputed<ColorValue>(root, "color").Should().Be(ColorValue.Parse("red".AsSpan()));
    }

    [Fact]
    public void Unstyled_text_uses_the_terminal_default_foreground()
    {
        // Before: the initial color was an explicit (170,170,170), so every unstyled cell
        // carried SGR 37 — grey-on-white on a light terminal.
        var output = RenderAnsi("B { color: red; }", new Leaf("A", "hello"));
        output.Should().NotContain("\u001b[37m");
        output.Should().Contain("hello");
    }

    [Theory]
    [InlineData("#88ccff", "\u001b[96m")] // light blue: bright cyan, not silver (37)
    [InlineData("#ff0000", "\u001b[91m")]
    [InlineData("#f00", "\u001b[91m")]
    [InlineData("#ff000080", "\u001b[91m")]
    [InlineData("#800080", "\u001b[35m")]
    [InlineData("orange", "\u001b[93m")]
    [InlineData("#c8c8d2", "\u001b[37m")] // near-grey stays grey
    [InlineData("red", "\u001b[31m")] // ANSI names map exactly as before
    [InlineData("yellow", "\u001b[33m")]
    [InlineData("gray", "\u001b[90m")]
    [InlineData("brightblue", "\u001b[94m")]
    public void Standard_color_system_keeps_hue_when_downgrading(string color, string expectedSgr)
    {
        var root = new Leaf("A", "x");
        var registry = StylingProperties.CreateRegistry();
        var sheet = new CssStylesheetParser(new CssSelectorLanguage(), registry).Parse($"A {{ color: {color}; }}").Stylesheet;
        var cascade = new Cascade(registry).Compute(root, sheet);
        var projection = new SpectreProjection { ColorSystem = ColorSystem.Standard };

        Render(projection.Project(root, cascade), ansi: true).Should().Contain(expectedSgr);
    }

    [Fact]
    public void Without_a_target_color_system_24_bit_colors_pass_through()
    {
        var root = new Leaf("A", "x");
        var registry = StylingProperties.CreateRegistry();
        var sheet = new CssStylesheetParser(new CssSelectorLanguage(), registry).Parse("A { color: #88ccff; }").Stylesheet;
        var cascade = new Cascade(registry).Compute(root, sheet);

        Render(new SpectreProjection().Project(root, cascade), ansi: true, ColorSystemSupport.TrueColor)
            .Should().Contain("\u001b[38;2;136;204;255m");
    }

    [Fact]
    public void Control_characters_in_data_are_not_written_raw()
    {
        var output = RenderAnsi("A { color: red; }", new Leaf("A", "evil\u001b]0;pwned\u0007\u001b[2J\u009b"));
        output.Should().NotContain("\u001b]");
        output.Should().NotContain("\u0007");
        output.Should().NotContain("\u001b[2J");
        output.Should().NotContain("\u009b");
        output.Should().Contain("evil");
    }

    [Fact]
    public void Projection_of_a_very_deep_tree_does_not_overflow_the_stack()
    {
        var root = new Leaf("N", "root");
        var cursor = root;
        for (var i = 0; i < 50_000; i++)
        {
            var child = new Leaf("N", "n" + i);
            cursor.Add(child);
            cursor = child;
        }

        var registry = StylingProperties.CreateRegistry();
        var sheet = new CssStylesheetParser(new CssSelectorLanguage(), registry).Parse("N { color: red; }").Stylesheet;

        string? text = null;
        Exception? error = null;
        var thread = new Thread(
            () =>
            {
                try
                {
                    var cascade = new Cascade(registry).Compute(root, sheet);
                    text = Render(new SpectreProjection().Project(root, cascade), ansi: false);
                }
                catch (Exception ex)
                {
                    error = ex;
                }
            },
            maxStackSize: 1024 * 1024);
        thread.Start();
        thread.Join();

        error.Should().BeNull();
        text.Should().Contain("n49999");
    }

    private static string RenderAnsi(string css, Leaf root)
    {
        var registry = StylingProperties.CreateRegistry();
        var sheet = new CssStylesheetParser(new CssSelectorLanguage(), registry).Parse(css).Stylesheet;
        var cascade = new Cascade(registry).Compute(root, sheet);
        return Render(new SpectreProjection().Project(root, cascade), ansi: true);
    }

    internal static string Render(IRenderable renderable, bool ansi, ColorSystemSupport colors = ColorSystemSupport.Standard)
    {
        var writer = new StringWriter();
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = ansi ? AnsiSupport.Yes : AnsiSupport.No,
            ColorSystem = ansi ? colors : ColorSystemSupport.NoColors,
            Out = new AnsiConsoleOutput(writer),
        });
        console.Profile.Width = 80;
        console.Write(renderable);
        return writer.ToString();
    }

    internal sealed class Leaf(string kind, string text) : ITreeNode
    {
        private readonly List<Leaf> _children = new();

        public string Kind { get; } = kind;

        public string? Id => null;

        public IReadOnlySet<string> Classes { get; } = new HashSet<string>();

        public IReadOnlySet<string> PseudoStates { get; } = new HashSet<string>();

        public ITreeNode? Parent { get; private set; }

        public IEnumerable<ITreeNode> Children => _children;

        public object? Underlying { get; } = text;

        public Leaf Add(Leaf child)
        {
            child.Parent = this;
            _children.Add(child);
            return this;
        }

        public bool TryGetAttribute(string name, out object? value)
        {
            value = null;
            return false;
        }
    }
}
