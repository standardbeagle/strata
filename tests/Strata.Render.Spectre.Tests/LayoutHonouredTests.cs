namespace Strata.Render.Spectre.Tests;

using global::Spectre.Console;
using global::Spectre.Console.Rendering;
using Strata.Core;
using Strata.Css;
using Strata.Properties.Styling;
using Size = Strata.Layout.Yoga.Size;

/// <summary>
/// Given a size, the projection draws every node at the rectangle the layout computed: flex rows,
/// the box model, sizes, <c>display: none</c> and <c>overflow</c>. Before, only grids, absolute
/// children and dialogs were placed; everything else was drawn one node per line.
/// </summary>
public sealed class LayoutHonouredTests
{
    [Fact]
    public void A_flex_row_draws_its_items_side_by_side()
    {
        // Before: "one", "two", "three" on three lines.
        var root = new Node("Row")
            .Add(new Node("Item", "one"))
            .Add(new Node("Item", "two"))
            .Add(new Node("Item", "three"));

        Draw("Row { display: flex; flex-direction: row; gap: 1; }", root).Should().Equal("one two three");
    }

    [Fact]
    public void A_flex_row_reverse_and_justify_content_place_items()
    {
        var root = new Node("Row")
            .Add(new Node("Item", "a"))
            .Add(new Node("Item", "b"));

        Draw("Row { display: flex; flex-direction: row-reverse; width: 10; justify-content: flex-start; }", root)
            .Should().Equal("        ba");
    }

    [Fact]
    public void Display_none_is_not_drawn_with_or_without_a_layout()
    {
        var root = new Node("Col")
            .Add(new Node("Item", "shown"))
            .Add(new Node("Item", "hidden").Class("gone"))
            .Add(new Node("Item", "after"));
        const string Css = "Col { display: flex; flex-direction: column; } .gone { display: none; }";

        Draw(Css, root).Should().Equal("shown", "after");
        Lines(RenderToText(new SpectreProjection().Project(root, StyleOf(Css, root)))).Should().Equal("shown", "after");
    }

    [Fact]
    public void Padding_and_margin_offset_the_text()
    {
        // Before: padding and margin were ignored outside dialogs: "x" at column 0, row 0.
        var root = new Node("Col").Add(new Node("Item", "x"));

        Draw("Item { margin-left: 2; padding: 1 3; }", root).Should().Equal("", "     x");
    }

    [Fact]
    public void Width_wraps_text_to_the_box_and_text_align_aligns_it()
    {
        var root = new Node("Col")
            .Add(new Node("Item", "alpha beta").Class("wrap"))
            .Add(new Node("Item", "right").Class("right"));

        Draw(".wrap { width: 6; } .right { width: 10; text-align: right; }", root)
            .Should().Equal("alpha", "beta", "     right");
    }

    [Fact]
    public void A_bordered_box_in_a_row_sits_beside_its_sibling()
    {
        var root = new Node("Row")
            .Add(new Node("Item", "ab").Class("box"))
            .Add(new Node("Item", "cd"));

        Draw("Row { display: flex; align-items: flex-start; } .box { border: solid; }", root)
            .Should().Equal("┌──┐cd", "│ab│", "└──┘");
    }

    [Fact]
    public void Overflow_visible_lets_text_spill_and_hidden_clips_it()
    {
        var spill = new Node("Col").Add(new Node("Item", "abcdefgh").Class("box"));
        var clipped = new Node("Col").Add(new Node("Item", "abcdefgh").Class("box"));

        Draw(".box { width: 4; wrap: nowrap; }", spill).Should().Equal("abcdefgh");
        Draw(".box { width: 4; wrap: nowrap; overflow: hidden; }", clipped).Should().Equal("abcd");
    }

    [Fact]
    public void Overflow_ellipsis_ends_a_cut_line_with_an_ellipsis()
    {
        var root = new Node("Col")
            .Add(new Node("Item", "abcdefgh").Class("box"))
            .Add(new Node("Item", "abc").Class("box"));

        Draw(".box { width: 4; wrap: nowrap; overflow: ellipsis; }", root).Should().Equal("abc…", "abc");
    }

    [Fact]
    public void Overflow_hidden_on_a_container_clips_its_children()
    {
        var root = new Node("Col")
            .Add(new Node("Box").Class("box")
                .Add(new Node("Item", "first"))
                .Add(new Node("Item", "second"))
                .Add(new Node("Item", "third")))
            .Add(new Node("Item", "after"));

        Draw(".box { height: 2; overflow: hidden; width: 3; wrap: nowrap; } Item { flex-shrink: 0; }", root).Should().Equal("fir", "sec", "after");
    }

    [Fact]
    public void A_background_fills_the_whole_box()
    {
        var root = new Node("Col").Add(new Node("Item", "ab").Class("bg"));

        var ansi = RenderAnsi(".bg { width: 4; background: #0000ff; }", root);

        ansi.Should().Contain("ab  ", "the two cells after the text are the box's too");
    }

    [Fact]
    public void A_translucent_background_blends_with_the_background_behind_it()
    {
        // Before: #ff000080 drew as solid red (255;0;0).
        var root = new Node("Col").Class("blue").Add(new Node("Item", "x").Class("veil"));

        var ansi = RenderAnsi(".blue { background: #0000ff; display: flex; flex-direction: column; } .veil { background: #ff000080; }", root);

        ansi.Should().Contain("48;2;128;0;127").And.NotContain("48;2;255;0;0");
    }

    [Fact]
    public void A_translucent_color_blends_with_its_cell_background()
    {
        var root = new Node("Col").Add(new Node("Item", "x").Class("t"));

        var ansi = RenderAnsi(".t { background: #000000; color: #ffffff80; }", root);

        ansi.Should().Contain("38;2;128;128;128");
    }

    [Theory]
    [InlineData("#ff000080", "48;2;255;0;0")] // at least half opaque: drawn opaque
    [InlineData("#ff00007f", null)] // less: left out, the terminal's default shows
    public void With_nothing_behind_it_a_translucent_color_rounds_to_opaque_or_none(string css, string? expected)
    {
        var root = new Node("Col").Add(new Node("Item", "x").Class("t"));

        var ansi = RenderAnsi($".t {{ background: {css}; width: 2; }}", root);

        if (expected is null)
        {
            ansi.Should().NotContain("48;2");
        }
        else
        {
            ansi.Should().Contain(expected);
        }
    }

    [Fact]
    public void A_known_terminal_background_is_blended_with()
    {
        var root = new Node("Item", "x");
        var cascade = StyleOf("Item { background: #ff000080; }", root);
        var projection = new SpectreProjection { TerminalBackground = new ColorValue(0, 0, 255) };

        RenderAnsi(projection.Project(root, cascade)).Should().Contain("48;2;128;0;127");
    }

    private static string[] Draw(string css, Node root, int width = 40)
    {
        var cascade = StyleOf(css, root);
        return Lines(RenderToText(new SpectreProjection().Project(root, cascade, new Size(width, -1)), width));
    }

    private static string RenderAnsi(string css, Node root)
    {
        var cascade = StyleOf(css, root);
        return RenderAnsi(new SpectreProjection().Project(root, cascade, new Size(20, -1)));
    }

    private static string RenderAnsi(IRenderable renderable)
    {
        var writer = new StringWriter();
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.Yes,
            ColorSystem = ColorSystemSupport.TrueColor,
            Out = new AnsiConsoleOutput(writer),
        });
        console.Profile.Width = 20;
        console.Write(renderable);
        return writer.ToString();
    }

    private static ICascadeResult StyleOf(string css, ITreeNode root)
    {
        var registry = StylingProperties.CreateRegistry();
        LayoutProperties.RegisterAll(registry);
        var stylesheet = new CssStylesheetParser(new CssSelectorLanguage(), registry).Parse(css).ThrowIfErrors();
        return new Cascade(registry).Compute(root, stylesheet);
    }

    private static string RenderToText(IRenderable renderable, int width = 40)
    {
        var writer = new StringWriter();
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors,
            Out = new AnsiConsoleOutput(writer),
        });
        console.Profile.Width = width;
        console.Profile.Capabilities.Unicode = true;
        console.Write(renderable);
        return writer.ToString();
    }

    private static string[] Lines(string text)
    {
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Select(l => l.TrimEnd()).ToList();
        while (lines.Count > 0 && lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return lines.ToArray();
    }

    private sealed class Node(string kind, string? text = null) : ITreeNode
    {
        private readonly List<Node> _children = new();
        private readonly HashSet<string> _classes = new();

        public string Kind { get; } = kind;

        public string? Id => null;

        public IReadOnlySet<string> Classes => _classes;

        public IReadOnlySet<string> PseudoStates { get; } = new HashSet<string>();

        public ITreeNode? Parent { get; private set; }

        public IEnumerable<ITreeNode> Children => _children;

        public object? Underlying { get; } = text;

        public Node Class(string name)
        {
            _classes.Add(name);
            return this;
        }

        public Node Add(Node child)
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
