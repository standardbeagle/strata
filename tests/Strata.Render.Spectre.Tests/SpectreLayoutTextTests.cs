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
/// <see cref="SpectreProjection.ComputeLayout"/> and the <c>Project(root, cascade, Size)</c>
/// overload size each leaf by the text the projection draws, so boxes fit what is drawn.
/// </summary>
public sealed class SpectreLayoutTextTests
{
    private readonly ITestOutputHelper _output;

    public SpectreLayoutTextTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void A_right_and_bottom_anchored_label_lands_inside_its_container()
    {
        // An absolute label with auto size anchored to the bottom-right corner of a 30x4 panel.
        // Unmeasured (the layout pass without a text selector) it is 0x0, so its corner sits on
        // the panel's corner and the text spills past it: "NEW" drawn at column 30, row 4.
        // Measured it is 3x1 and ends at the corner: column 27, row 3, painted on the panel's rows.
        var root = new Node("Panel", "panel")
            .Add(new Node("Body", text: "body"))
            .Add(new Node("Badge", "badge", text: "NEW"));
        var cascade = StyleOf(
            """
            #panel { display: flex; flex-direction: column; width: 30; height: 4; }
            #badge { position: absolute; right: 0; bottom: 0; }
            """,
            root);
        var projection = new SpectreProjection();
        var badge = root.Children.Last();

        var unmeasured = YogaLayoutPass.Compute(root, cascade, new Size(80, 24));
        var measured = projection.ComputeLayout(root, cascade, new Size(80, 24));
        var before = RenderToText(projection.Project(root, cascade, unmeasured));
        var after = RenderToText(projection.Project(root, cascade, new Size(80, 24)));
        _output.WriteLine("before:\n" + before + "\nafter:\n" + after);

        unmeasured.GetRect(badge).Should().Be(new Rect(30, 4, 0, 0));
        measured.GetRect(badge).Should().Be(new Rect(27, 3, 3, 1));
        Lines(before).Should().Equal("body", "", "", "", new string(' ', 30) + "NEW");
        Lines(after).Should().Equal("body", "", "", new string(' ', 27) + "NEW");
    }

    [Fact]
    public void A_button_is_measured_with_its_chrome()
    {
        var root = new Node("Bar", "bar")
            .Add(new Node("Button", text: "OK"))
            .Add(new Node("Label", text: "next"));
        var cascade = StyleOf("#bar { display: flex; flex-direction: row; align-items: flex-start; gap: 1; }", root);
        var projection = new SpectreProjection();

        var layout = projection.ComputeLayout(root, cascade, new Size(80, 24));
        _output.WriteLine($"button {layout.GetRect(root.Children.First())}, label {layout.GetRect(root.Children.Last())}");

        projection.DrawnText(root.Children.First()).Should().Be("[ OK ]");
        layout.GetRect(root.Children.First()).Should().Be(new Rect(0, 0, 6, 1));
        layout.GetRect(root.Children.Last()).Should().Be(new Rect(7, 0, 4, 1));
    }

    [Fact]
    public void The_measured_width_is_the_drawn_width_for_tabs_controls_and_wide_text()
    {
        var root = new Node("Col", "col")
            .Add(new Node("Cell", text: "a\tb"))
            .Add(new Node("Cell", text: "\u001b[2J"))
            .Add(new Node("Cell", text: "日本"));
        var cascade = StyleOf("#col { display: flex; flex-direction: column; align-items: flex-start; }", root);
        var projection = new SpectreProjection();

        var layout = projection.ComputeLayout(root, cascade, new Size(80, 24));
        var drawn = Lines(RenderToText(projection.Project(root, cascade, new Size(80, 24))));

        var cells = root.Children.ToList();
        drawn.Should().Equal("a       b", "␛[2J", "日本");
        layout.GetRect(cells[0]).Width.Should().Be(9);
        layout.GetRect(cells[1]).Width.Should().Be(4);
        layout.GetRect(cells[2]).Width.Should().Be(4);
    }

    [Fact]
    public void Without_layout_properties_the_size_overload_renders_in_document_order()
    {
        var root = new Node("Window", "win")
            .Add(new Node("Cell", text: "first"))
            .Add(new Node("Cell", text: "second"));
        var cascade = StyleOf("Cell { color: white; }", root);

        var text = RenderToText(new SpectreProjection().Project(root, cascade, new Size(40, 10)));

        Lines(text).Should().Equal("first", "second");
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
        private readonly List<Node> _children = new();
        private readonly string? _text;

        public Node(string kind, string? id = null, string? text = null)
        {
            Kind = kind;
            Id = id;
            _text = text;
        }

        public string Kind { get; }

        public string? Id { get; }

        public IReadOnlySet<string> Classes { get; } = new HashSet<string>();

        public IReadOnlySet<string> PseudoStates { get; } = new HashSet<string>();

        public ITreeNode? Parent { get; private set; }

        public IEnumerable<ITreeNode> Children => _children;

        public object? Underlying => _text;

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
