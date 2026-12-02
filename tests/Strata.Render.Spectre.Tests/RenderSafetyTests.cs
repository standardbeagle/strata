namespace Strata.Render.Spectre.Tests;

using global::Spectre.Console;
using Strata.Core;
using Strata.Css;
using Strata.Properties.Styling;

/// <summary>
/// What reaches the terminal: data in node text and dialog titles must not drive it, and tabs must
/// not break alignment. Each case was reproduced in a real pseudo-terminal before the fix.
/// </summary>
public sealed class RenderSafetyTests
{
    [Theory]
    [InlineData("[red on white]injected[/]")]
    [InlineData("a[b")]
    [InlineData("x]y")]
    public void Dialog_title_is_shown_literally_not_parsed_as_markup(string title)
    {
        // The body is wide enough that the panel does not truncate its header.
        var dialog = new TitledNode("Dialog", title).Add(new TitledNode("Cell", new string('-', 40)));

        var output = Render(dialog, "Cell { color: red; }");

        // Before: PanelHeader parsed the title as Spectre markup, so "[red on white]" restyled the
        // border and a stray '[' or ']' threw InvalidOperationException out of the render.
        output.Should().Contain(title);
        output.Should().NotContain("\u001b[38;5;9;48;5;15m");
    }

    [Fact]
    public void Control_characters_in_a_dialog_title_are_escaped()
    {
        var dialog = new TitledNode("Dialog", "T\u001bc\u009b31m\u0007").Add(new TitledNode("Cell", "body"));

        var output = Render(dialog, "Cell { color: red; }");

        output.Should().NotContain("\u001bc", "ESC c (RIS) resets the terminal");
        output.Should().NotContain("\u009b");
        output.Should().NotContain("\u0007");
        output.Should().Contain("T␛c");
    }

    [Theory]
    [InlineData("‮")] // RLO
    [InlineData("‭")] // LRO
    [InlineData("‪")] // LRE
    [InlineData("‫")] // RLE
    [InlineData("‬")] // PDF
    [InlineData("⁦")] // LRI
    [InlineData("⁧")] // RLI
    [InlineData("⁨")] // FSI
    [InlineData("⁩")] // PDI
    public void Bidi_overrides_and_isolates_are_escaped_in_text_and_titles(string control)
    {
        var dialog = new TitledNode("Dialog", "title" + control + "exe.txt")
            .Add(new TitledNode("Cell", "report" + control + "fdp.exe"));

        var output = Render(dialog, "Cell { color: red; }");

        output.Should().NotContain(control);
        output.Should().Contain("report�fdp.exe");
        output.Should().Contain("title�exe.txt");
    }

    [Fact]
    public void Unpaired_surrogates_are_escaped_but_pairs_are_kept()
    {
        var output = Render(new TitledNode("Cell", "a\uD800b\uDC00c\U0001F600"), "Cell { color: red; }");

        output.Should().Contain("a�b�c\U0001F600");
    }

    [Fact]
    public void Tabs_expand_to_eight_cell_stops_so_borders_stay_aligned()
    {
        var dialog = new TitledNode("Dialog", "T")
            .Add(new TitledNode("Cell", "a\tb"))
            .Add(new TitledNode("Cell", "漢\tc\td"))
            .Add(new TitledNode("Cell", "plain text here"));

        var lines = Render(dialog, "Cell { color: red; }", ansi: false)
            .Split('\n')
            .Where(l => l.StartsWith('│'))
            .ToList();

        lines.Should().HaveCount(3);
        lines.Should().Contain(l => l.Contains("a       b", StringComparison.Ordinal));
        lines.Should().Contain(l => l.Contains("漢      c       d", StringComparison.Ordinal));
        lines.Should().NotContain(l => l.Contains('\t', StringComparison.Ordinal));

        // Every row's right border lands in the same terminal column.
        lines.Select(l => new global::Spectre.Console.Rendering.Segment(l.TrimEnd()).CellCount()).Distinct().Should().ContainSingle();
    }

    internal static string Render(TitledNode root, string css, bool ansi = true, ColorSystem? colorSystem = null)
    {
        var registry = StylingProperties.CreateRegistry();
        var sheet = new CssStylesheetParser(new CssSelectorLanguage(), registry).Parse(css).Stylesheet;
        var cascade = new Cascade(registry).Compute(root, sheet);
        var renderable = new SpectreProjection { ColorSystem = colorSystem }.Project(root, cascade);
        return ansi
            ? Render(renderable, colorSystem ?? ColorSystem.TrueColor)
            : StylingValueTests.Render(renderable, ansi: false);
    }

    internal static string Render(global::Spectre.Console.Rendering.IRenderable renderable, ColorSystem system)
    {
        var writer = new StringWriter();
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.Yes,
            ColorSystem = (ColorSystemSupport)system,
            Out = new AnsiConsoleOutput(writer),
        });
        console.Profile.Width = 80;
        console.Write(renderable);
        return writer.ToString();
    }

    /// <summary>A node whose text is its Underlying string and whose <c>Title</c> is that text too.</summary>
    internal sealed class TitledNode(string kind, string? text, string? id = null) : ITreeNode
    {
        public List<TitledNode> Kids { get; } = new();

        public string Kind { get; } = kind;

        public string? Id { get; } = id;

        public IReadOnlySet<string> Classes { get; } = new HashSet<string>();

        public IReadOnlySet<string> PseudoStates { get; } = new HashSet<string>();

        public ITreeNode? Parent { get; private set; }

        public IEnumerable<ITreeNode> Children => Kids;

        public object? Underlying { get; } = text;

        public TitledNode Add(TitledNode child)
        {
            child.Parent = this;
            Kids.Add(child);
            return this;
        }

        public bool TryGetAttribute(string name, out object? value)
        {
            value = text;
            return name == "Title" && text is not null;
        }
    }
}
