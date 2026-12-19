namespace Strata.Render.Spectre.Tests;

using global::Spectre.Console;
using global::Spectre.Console.Rendering;
using Strata.Core;
using Strata.Core.Properties;
using Strata.Css;
using Strata.Properties.Styling;
using Size = Strata.Layout.Yoga.Size;

/// <summary>
/// The <c>border</c> shorthand and its <c>border-style</c>/<c>border-color</c> longhands, and the
/// Spectre projection drawing them as a one-cell box around the node.
/// </summary>
public sealed class BorderTests
{
    private static IPropertyRegistry Registry()
    {
        var registry = StylingProperties.CreateRegistry();
        LayoutProperties.RegisterAll(registry);
        return registry;
    }

    private static IReadOnlyList<Declaration> Declarations(string block)
    {
        var parsed = new CssStylesheetParser(new CssSelectorLanguage(), Registry()).Parse($"a {{ {block} }}");
        parsed.Diagnostics.Should().BeEmpty();
        return parsed.Stylesheet.Rules.Single().Declarations;
    }

    /// <summary>The longhands a <c>border</c> declaration sets, as "style color".</summary>
    private static string Border(string value)
    {
        var d = Declarations($"border: {value};");
        d.Select(x => x.Property).Should().Equal("border-style", "border-color");
        return $"{((EnumValue)d[0].Value).Value} {Show((ColorValue)d[1].Value)}";
    }

    private static string Show(ColorValue c) => c == ColorValue.Transparent ? "transparent" : $"#{c.R:x2}{c.G:x2}{c.B:x2}";

    [Theory]
    [InlineData("solid", "solid transparent")]
    [InlineData("solid #ff0000", "solid #ff0000")]
    [InlineData("#00ff00 double", "double #00ff00")]
    [InlineData("thin rounded #0000ff", "rounded #0000ff")]
    [InlineData("#0000ff 1 heavy", "heavy #0000ff")]
    [InlineData("rgb(255, 0, 0) ascii", "ascii #ff0000")]
    [InlineData("#ff0000", "none #ff0000")] // an omitted style is reset to none
    [InlineData("none", "none transparent")]
    [InlineData("0 solid", "none transparent")] // CSS: a zero width draws no border
    [InlineData("medium dashed", "dashed transparent")]
    [InlineData("SOLID", "solid transparent")]
    public void The_border_shorthand_sets_style_and_color_in_any_order(string value, string expected)
    {
        Border(value).Should().Be(expected);
    }

    [Theory]
    [InlineData("solid solid")]
    [InlineData("1px solid")]
    [InlineData("solid red blue")]
    [InlineData("-1 solid")]
    [InlineData("wavy")]
    [InlineData("1 2 solid")]
    public void An_invalid_border_drops_the_declaration(string value)
    {
        var parsed = new CssStylesheetParser(new CssSelectorLanguage(), Registry()).Parse($"a {{ border: {value}; }}");

        parsed.Diagnostics.Should().ContainSingle().Which.Message.Should().StartWith("Invalid value for 'border'");
    }

    [Theory]
    [InlineData("hidden", "none")]
    [InlineData("groove", "solid")]
    [InlineData("ridge", "solid")]
    [InlineData("inset", "solid")]
    [InlineData("outset", "solid")]
    [InlineData("dotted", "dotted")]
    public void Css_border_styles_without_a_terminal_form_read_as_the_nearest_one(string style, string expected)
    {
        ((EnumValue)Declarations($"border-style: {style};")[0].Value).Value.Should().Be(expected);
    }

    [Fact]
    public void Border_keywords_reach_both_longhands()
    {
        Declarations("border: unset;").Select(d => $"{d.Property}={d.Value}")
            .Should().Equal("border-style=unset", "border-color=unset");
    }

    [Fact]
    public void Border_properties_do_not_inherit()
    {
        var registry = Registry();
        foreach (var name in new[] { "border", "border-style", "border-color" })
        {
            registry.TryGet(name, out var descriptor).Should().BeTrue();
            descriptor!.Inherits.Should().BeFalse(name);
        }
    }

    // ---------------------------------------------------------------- drawing

    private static ICascadeResult StyleOf(string css, ITreeNode root)
    {
        var registry = Registry();
        var stylesheet = new CssStylesheetParser(new CssSelectorLanguage(), registry).Parse(css).ThrowIfErrors();
        return new Cascade(registry).Compute(root, stylesheet);
    }

    private static string[] Draw(IRenderable renderable)
    {
        var writer = new StringWriter();
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors,
            Out = new AnsiConsoleOutput(writer),
        });
        console.Profile.Width = 80;
        console.Profile.Capabilities.Unicode = true;
        console.Write(renderable);
        var lines = writer.ToString().Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').Select(l => l.TrimEnd()).ToList();
        while (lines.Count > 0 && lines[^1].Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return lines.ToArray();
    }

    [Theory]
    [InlineData("solid", "┌──┐", "│ok│", "└──┘")]
    [InlineData("dashed", "┌──┐", "│ok│", "└──┘")] // Spectre has no dashed box: drawn solid
    [InlineData("rounded", "╭──╮", "│ok│", "╰──╯")]
    [InlineData("double", "╔══╗", "║ok║", "╚══╝")]
    [InlineData("heavy", "┏━━┓", "┃ok┃", "┗━━┛")]
    public void A_bordered_leaf_is_drawn_in_a_one_cell_box(string style, string top, string middle, string bottom)
    {
        var root = new Node("List")
            .Add(new Node("Label", "x"))
            .Add(new Node("Tag", "ok"));
        var cascade = StyleOf($"Tag {{ border-style: {style}; }}", root);

        Draw(new SpectreProjection().Project(root, cascade)).Should().Equal("x", top, middle, bottom);
    }

    [Fact]
    public void A_bordered_container_boxes_all_its_children()
    {
        var root = new Node("Root")
            .Add(new Node("Box")
                .Add(new Node("Label", "one"))
                .Add(new Node("Label", "two")))
            .Add(new Node("Label", "after"));
        var cascade = StyleOf("Box { border: solid; }", root);

        Draw(new SpectreProjection().Project(root, cascade)).Should().Equal("┌───┐", "│one│", "│two│", "└───┘", "after");
    }

    [Fact]
    public void The_drawn_box_is_the_size_the_layout_gave_it()
    {
        var leaf = new Node("Leaf", "abc");
        var root = new Node("Root").Add(leaf);
        var cascade = StyleOf("Root { display: flex; flex-direction: column; align-items: flex-start; } Leaf { border: solid; }", root);
        var projection = new SpectreProjection();

        projection.ComputeLayout(root, cascade, new Size(40, 10)).GetRect(leaf).Should().Be(new Strata.Layout.Yoga.Rect(0, 0, 5, 3));
        Draw(projection.Project(root, cascade, new Size(40, 10))).Should().Equal("┌───┐", "│abc│", "└───┘");
    }

    [Theory]
    [InlineData("border: solid #ff0000;", 255, 0, 0)]
    [InlineData("border: solid; color: #00ff00;", 0, 255, 0)] // currentcolor
    [InlineData("border: solid #ff0000; color: #00ff00;", 255, 0, 0)]
    public void The_border_color_defaults_to_the_text_color(string css, byte r, byte g, byte b)
    {
        var root = new Node("Tag", "ok");
        var cascade = StyleOf($"Tag {{ {css} }}", root);

        var panel = new SpectreProjection().Project(root, cascade).Should().BeOfType<Panel>().Subject;
        panel.BorderStyle!.Value.Foreground.Should().Be(new Color(r, g, b));
    }

    [Fact]
    public void Without_any_color_the_border_uses_the_terminal_default()
    {
        var root = new Node("Tag", "ok");
        var cascade = StyleOf("Tag { border: solid; }", root);

        var panel = new SpectreProjection().Project(root, cascade).Should().BeOfType<Panel>().Subject;
        panel.BorderStyle!.Value.Foreground.Should().Be(Color.Default);
    }

    [Fact]
    public void A_dialog_keeps_its_own_rounded_frame()
    {
        var root = new Node("Dialog", "hi");
        var cascade = StyleOf("Dialog { border: double; }", root);

        var panel = new SpectreProjection().Project(root, cascade).Should().BeOfType<Panel>().Subject;
        panel.Border.Should().BeSameAs(BoxBorder.Rounded);
    }

    private sealed class Node(string kind, string? text = null) : ITreeNode
    {
        private readonly List<Node> _children = new();

        public string Kind { get; } = kind;

        public string? Id => null;

        public IReadOnlySet<string> Classes { get; } = new HashSet<string>();

        public IReadOnlySet<string> PseudoStates { get; } = new HashSet<string>();

        public ITreeNode? Parent { get; private set; }

        public IEnumerable<ITreeNode> Children => _children;

        public object? Underlying { get; } = text;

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
