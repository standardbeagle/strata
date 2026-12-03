namespace Strata.Render.Spectre.Tests;

using global::Spectre.Console;
using global::Spectre.Console.Rendering;
using Strata.Core;
using Strata.Css;
using Strata.Layout.Yoga;
using Strata.Properties.Styling;
using Xunit.Abstractions;
using Size = Strata.Layout.Yoga.Size;

/// <summary>
/// With a layout, a dialog's box is the size of the panel drawn for it (border, title, blank ring),
/// and absolutely positioned children are painted over the content at their rects instead of on
/// lines of their own. Every expectation is the exact text a no-colour 80-column console gets.
/// </summary>
public sealed class SpectreOverlayAndFrameTests
{
    private readonly ITestOutputHelper _output;

    public SpectreOverlayAndFrameTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void A_dialog_leaf_is_measured_with_its_frame()
    {
        // Before: ComputeLayout measured only the text, so the dialog's box was 12x1 and the label
        // after it was laid out on row 1, while the panel drew 16x3 over rows 0-2:
        //   rect (0,0,12,1), label (0,1,4,1)
        //   ╭─Confirm──────╮
        //   │ Delete file? │
        //   ╰──────────────╯
        //   next
        var root = new Node("Col", "col")
            .Add(new Node("Dialog", text: "Delete file?", title: "Confirm"))
            .Add(new Node("Label", text: "next"));
        var cascade = StyleOf("#col { display: flex; flex-direction: column; align-items: flex-start; }", root);
        var projection = new SpectreProjection();

        var layout = projection.ComputeLayout(root, cascade, new Size(80, 24));
        var drawn = Lines(RenderToText(projection.Project(root, cascade, layout)));
        _output.WriteLine(string.Join('\n', drawn));

        layout.GetRect(root.Kids[0]).Should().Be(new Rect(0, 0, 16, 5));
        layout.GetRect(root.Kids[1]).Should().Be(new Rect(0, 5, 4, 1));
        drawn.Should().Equal(
            "╭─Confirm──────╮",
            "│              │",
            "│ Delete file? │",
            "│              │",
            "╰──────────────╯",
            "next");
    }

    [Fact]
    public void A_dialog_is_at_least_as_wide_as_its_title_needs()
    {
        // Before: a 3x1 box, and the panel cut the title to fit its 3-cell body: "╭─Co…─╮".
        var root = new Node("Col", "col")
            .Add(new Node("Dialog", text: "OK?", title: "Confirm deletion"));
        var cascade = StyleOf("#col { display: flex; flex-direction: column; align-items: flex-start; }", root);
        var projection = new SpectreProjection();

        var layout = projection.ComputeLayout(root, cascade, new Size(80, 24));
        var drawn = Lines(RenderToText(projection.Project(root, cascade, layout)));
        _output.WriteLine(string.Join('\n', drawn));

        layout.GetRect(root.Kids[0]).Should().Be(new Rect(0, 0, 20, 5));
        drawn.Should().Equal(
            "╭─Confirm deletion─╮",
            "│                  │",
            "│ OK?              │",
            "│                  │",
            "╰──────────────────╯");
    }

    [Fact]
    public void A_dialog_container_holds_its_children_inside_the_frame()
    {
        var root = new Node("Col", "col")
            .Add(new Node("Dialog", "save", title: "Save")
                .Add(new Node("Label", text: "Name:"))
                .Add(new Node("Button", text: "OK")));
        var cascade = StyleOf("#col { display: flex; flex-direction: column; align-items: flex-start; }", root);
        var projection = new SpectreProjection();

        var layout = projection.ComputeLayout(root, cascade, new Size(80, 24));
        var drawn = Lines(RenderToText(projection.Project(root, cascade, layout)));
        _output.WriteLine(string.Join('\n', drawn));

        var dialog = root.Kids[0];
        layout.GetRect(dialog).Should().Be(new Rect(0, 0, 10, 6));
        layout.GetRect(dialog.Kids[0]).Should().Be(new Rect(2, 2, 6, 1));
        layout.GetRect(dialog.Kids[1]).Should().Be(new Rect(2, 3, 6, 1));
        drawn.Should().Equal(
            "╭─Save───╮",
            "│        │",
            "│ Name:  │",
            "│ [ OK ] │",
            "│        │",
            "╰────────╯");
    }

    [Fact]
    public void Without_layout_properties_a_dialog_still_renders_in_document_order()
    {
        // The frame is layout the projection adds; it does not turn a style-only tree into a laid
        // out one.
        var root = new Node("Col", "col").Add(new Node("Dialog", text: "hi", title: "T"));
        var cascade = StyleOf("Dialog { color: red; }", root);
        var projection = new SpectreProjection();

        var layout = projection.ComputeLayout(root, cascade, new Size(80, 24));
        var drawn = Lines(RenderToText(projection.Project(root, cascade, new Size(80, 24))));

        layout.Trivial.Should().BeTrue();
        drawn.Should().Equal("╭─T──╮", "│ hi │", "╰────╯");
    }

    [Fact]
    public void An_absolute_child_is_painted_over_the_content_at_its_rect()
    {
        // Before: the badge went on lines of its own below the content (one blank line for top: 1,
        // then the text indented 5):
        //   line one here
        //   line two here
        //   line three
        //
        //        NEW
        var root = new Node("Panel", "panel")
            .Add(new Node("Line", text: "line one here"))
            .Add(new Node("Line", text: "line two here"))
            .Add(new Node("Line", text: "line three"))
            .Add(new Node("Badge", "badge", text: "NEW"));
        var cascade = StyleOf(
            """
            #panel { display: flex; flex-direction: column; width: 20; height: 3; }
            #badge { position: absolute; top: 1; left: 5; }
            """,
            root);
        var projection = new SpectreProjection();

        var drawn = Lines(RenderToText(projection.Project(root, cascade, new Size(80, 24))));
        _output.WriteLine(string.Join('\n', drawn));

        drawn.Should().Equal("line one here", "line NEW here", "line three");
    }

    [Fact]
    public void A_bordered_container_overlays_its_absolute_child_inside_the_border()
    {
        // The canvas is the padding box: top/left count from inside the border, and the box is
        // drawn the size the layout gave it.
        var root = new Node("Panel", "panel")
            .Add(new Node("Line", text: "line one here"))
            .Add(new Node("Line", text: "line two here"))
            .Add(new Node("Line", text: "line three"))
            .Add(new Node("Badge", "badge", text: "NEW"));
        var cascade = StyleOf(
            """
            #panel { display: flex; flex-direction: column; width: 20; height: 5; border: solid; }
            #badge { position: absolute; top: 1; left: 5; }
            """,
            root);
        var projection = new SpectreProjection();

        var layout = projection.ComputeLayout(root, cascade, new Size(80, 24));
        var drawn = Lines(RenderToText(projection.Project(root, cascade, layout)));
        _output.WriteLine(string.Join('\n', drawn));

        layout.GetRect(root.Kids[3]).Should().Be(new Rect(6, 2, 3, 1));
        drawn.Should().Equal(
            "┌──────────────────┐",
            "│line one here     │",
            "│line NEW here     │",
            "│line three        │",
            "└──────────────────┘");
    }

    [Fact]
    public void A_css_border_on_a_dialog_is_its_frame_not_another_ring()
    {
        // The layout pass gives a bordered node one cell per side; the dialog's frame is drawn in
        // that cell, so the box is the size it is without the border, and the frame stays rounded.
        var root = new Node("Col", "col")
            .Add(new Node("Dialog", text: "Delete file?", title: "Confirm"))
            .Add(new Node("Label", text: "next"));
        var cascade = StyleOf(
            "#col { display: flex; flex-direction: column; align-items: flex-start; } Dialog { border: double; padding-left: 1; }",
            root);
        var projection = new SpectreProjection();

        var layout = projection.ComputeLayout(root, cascade, new Size(80, 24));
        var drawn = Lines(RenderToText(projection.Project(root, cascade, layout)));
        _output.WriteLine(string.Join('\n', drawn));

        layout.GetRect(root.Kids[0]).Should().Be(new Rect(0, 0, 17, 5));
        layout.GetRect(root.Kids[1]).Should().Be(new Rect(0, 5, 4, 1));
        drawn.Should().Equal(
            "╭─Confirm───────╮",
            "│               │",
            "│  Delete file? │",
            "│               │",
            "╰───────────────╯",
            "next");
    }

    [Fact]
    public void A_popup_dialog_overlays_the_screen_at_its_position()
    {
        var screen = new Node("Screen", "screen");
        for (var i = 0; i < 6; i++)
        {
            screen.Add(new Node("Row", text: new string('.', 24)));
        }

        screen.Add(new Node("Popup", "popup", text: "Saved", title: "Hi"));
        var cascade = StyleOf(
            """
            #screen { display: flex; flex-direction: column; width: 24; height: 6; }
            #popup  { position: absolute; top: 1; left: 2; }
            """,
            screen);
        var projection = new SpectreProjection();

        var layout = projection.ComputeLayout(screen, cascade, new Size(80, 24));
        var drawn = Lines(RenderToText(projection.Project(screen, cascade, layout)));
        _output.WriteLine(string.Join('\n', drawn));

        layout.GetRect(screen.Kids[6]).Should().Be(new Rect(2, 1, 9, 5));
        drawn.Should().Equal(
            "........................",
            "..╭─Hi────╮.............",
            "..│       │.............",
            "..│ Saved │.............",
            "..│       │.............",
            "..╰───────╯.............");
    }

    [Theory]
    [InlineData(5, 1, "AAAABB")] // a higher z-index paints over a lower one
    [InlineData(0, 0, "AABBBB")] // equal z-index: the later sibling paints over the earlier one
    public void Overlapping_absolute_children_paint_in_z_order(int zA, int zB, string expected)
    {
        var root = new Node("Panel", "panel")
            .Add(new Node("Float", "a", text: "AAAA"))
            .Add(new Node("Float", "b", text: "BBBB"));
        var cascade = StyleOf(
            $$"""
            #panel { display: flex; flex-direction: column; width: 10; height: 1; }
            #a { position: absolute; top: 0; left: 0; z-index: {{zA}}; }
            #b { position: absolute; top: 0; left: 2; z-index: {{zB}}; }
            """,
            root);

        var drawn = Lines(RenderToText(new SpectreProjection().Project(root, cascade, new Size(80, 24))));

        drawn.Should().Equal(expected);
    }

    [Fact]
    public void Painting_over_half_of_a_wide_character_blanks_the_other_half()
    {
        var root = new Node("Panel", "panel")
            .Add(new Node("Line", text: "日本"))
            .Add(new Node("Mark", "mark", text: "X"));
        var cascade = StyleOf(
            """
            #panel { display: flex; flex-direction: column; width: 10; height: 1; }
            #mark { position: absolute; top: 0; left: 1; }
            """,
            root);

        var drawn = Lines(RenderToText(new SpectreProjection().Project(root, cascade, new Size(80, 24))));

        drawn.Should().Equal(" X本");
    }

    [Fact]
    public void Overlaid_text_keeps_control_and_bidi_characters_escaped()
    {
        var root = new Node("Panel", "panel")
            .Add(new Node("Line", text: "0123456789"))
            .Add(new Node("Mark", "mark", text: "\u001b[2J‮ab"));
        var cascade = StyleOf(
            """
            #panel { display: flex; flex-direction: column; width: 12; height: 1; }
            #mark { position: absolute; top: 0; left: 2; }
            """,
            root);

        var text = RenderToText(new SpectreProjection().Project(root, cascade, new Size(80, 24)));

        text.Should().NotContain("\u001b").And.NotContain("‮");
        Lines(text).Should().Equal("01␛[2J�ab9");
    }

    private static ICascadeResult StyleOf(string css, ITreeNode root)
    {
        var registry = StylingProperties.CreateRegistry();
        LayoutProperties.RegisterAll(registry);
        var stylesheet = new CssStylesheetParser(new CssSelectorLanguage(), registry).Parse(css).ThrowIfErrors();
        return new Cascade(registry).Compute(root, stylesheet);
    }

    private static string RenderToText(IRenderable renderable)
    {
        var writer = new StringWriter();
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors,
            Out = new AnsiConsoleOutput(writer),
        });
        console.Profile.Width = 80;
        console.Write(renderable);
        return writer.ToString();
    }

    // Each line without trailing blanks, and no blank lines at the end.
    private static string[] Lines(string text)
    {
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Select(l => l.TrimEnd()).ToList();
        while (lines.Count > 0 && lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return lines.ToArray();
    }

    private sealed class Node : ITreeNode
    {
        private readonly string? _text;
        private readonly string? _title;

        public Node(string kind, string? id = null, string? text = null, string? title = null)
        {
            Kind = kind;
            Id = id;
            _text = text;
            _title = title;
        }

        public List<Node> Kids { get; } = new();

        public string Kind { get; }

        public string? Id { get; }

        public IReadOnlySet<string> Classes { get; } = new HashSet<string>();

        public IReadOnlySet<string> PseudoStates { get; } = new HashSet<string>();

        public ITreeNode? Parent { get; private set; }

        public IEnumerable<ITreeNode> Children => Kids;

        public object? Underlying => _text;

        public Node Add(Node child)
        {
            child.Parent = this;
            Kids.Add(child);
            return this;
        }

        public bool TryGetAttribute(string name, out object? value)
        {
            value = name == "Title" ? _title : null;
            return value is not null;
        }
    }
}
