using Strata.Core;
using Strata.Css;
using Strata.Properties.Styling;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using TgColor = Terminal.Gui.Drawing.Color;

namespace Strata.Render.TerminalGui.Tests;

/// <summary>
/// Text styles, borders and partially transparent colors in the Terminal.Gui projection. Before,
/// bold, italic, underline and <c>border</c> were ignored, and any alpha above 0 drew the color opaque.
/// </summary>
public sealed class TerminalGuiStylingTests
{
    private static View Project(string css, RenderTestNode root, TerminalGuiProjection projection)
    {
        var registry = StylingProperties.CreateRegistry();
        LayoutProperties.RegisterAll(registry);
        var sheet = new CssStylesheetParser(new CssSelectorLanguage(), registry).Parse(css).ThrowIfErrors();
        return projection.Project(root, new Cascade(registry).Compute(root, sheet));
    }

    [Theory]
    [InlineData("font-weight: bold", TextStyle.Bold)]
    [InlineData("font-style: italic", TextStyle.Italic)]
    [InlineData("text-decoration: underline", TextStyle.Underline)]
    [InlineData("text-decoration: line-through", TextStyle.Strikethrough)]
    [InlineData("font-weight: bold; text-decoration: underline", TextStyle.Bold | TextStyle.Underline)]
    [InlineData("color: red", TextStyle.None)]
    public void Text_properties_become_the_attribute_text_style(string css, TextStyle expected)
    {
        var leaf = new RenderTestNode("Row", text: "x");
        using var projection = new TerminalGuiProjection();

        var view = Project($"Row {{ {css}; }}", leaf, projection);

        view.GetScheme().Normal.Style.Should().Be(expected);
    }

    [Fact]
    public void Text_styles_are_kept_when_the_view_is_updated()
    {
        var leaf = new RenderTestNode("Row", text: "x");
        using var projection = new TerminalGuiProjection();
        Project("Row { color: red; }", leaf, projection);

        var view = Project("Row { font-style: italic; }", leaf, projection);

        view.GetScheme().Normal.Style.Should().Be(TextStyle.Italic);
    }

    [Theory]
    [InlineData("solid", LineStyle.Single)]
    [InlineData("rounded", LineStyle.Rounded)]
    [InlineData("double", LineStyle.Double)]
    [InlineData("heavy", LineStyle.Heavy)]
    [InlineData("dashed", LineStyle.Dashed)]
    [InlineData("dotted", LineStyle.Dotted)]
    [InlineData("ascii", LineStyle.Single)]
    public void A_border_style_draws_a_border_adornment(string style, LineStyle expected)
    {
        var leaf = new RenderTestNode("Row", text: "x");
        using var projection = new TerminalGuiProjection();

        var view = Project($"Row {{ border-style: {style}; }}", leaf, projection);

        view.BorderStyle.Should().Be(expected);
        view.Border!.Thickness.Should().Be(new Thickness(1));
    }

    [Fact]
    public void Removing_the_border_takes_the_adornment_away()
    {
        var leaf = new RenderTestNode("Row", text: "x");
        using var projection = new TerminalGuiProjection();
        Project("Row { border: solid; }", leaf, projection);

        var view = Project("Row { color: red; }", leaf, projection);

        view.BorderStyle.Should().Be(LineStyle.None);
    }

    [Theory]
    [InlineData("border: solid #00ff00; color: #ff0000;", 0, 255, 0)]
    [InlineData("border: solid; color: #ff0000;", 255, 0, 0)] // currentcolor
    public void The_border_is_drawn_in_the_border_color(string css, byte r, byte g, byte b)
    {
        var leaf = new RenderTestNode("Row", text: "x");
        using var projection = new TerminalGuiProjection();

        var view = Project($"Row {{ {css} }}", leaf, projection);

        var borderView = view.Border!.View.Should().BeAssignableTo<View>().Subject;
        borderView.GetScheme().Normal.Foreground.Should().Be(new TgColor(r, g, b));
    }

    [Fact]
    public void A_translucent_background_blends_with_the_ancestor_background()
    {
        var row = new RenderTestNode("Row", text: "x");
        var root = new RenderTestNode("Table");
        root.Add(row);
        using var projection = new TerminalGuiProjection();

        Project("Table { background: #0000ff; } Row { background: #ff000080; }", root, projection);

        projection.TryGetView(row, out var view).Should().BeTrue();
        view!.GetScheme().Normal.Background.Should().Be(new TgColor(128, 0, 127));
    }

    [Fact]
    public void A_transparent_background_shows_the_ancestor_background()
    {
        var row = new RenderTestNode("Row", text: "x");
        var root = new RenderTestNode("Table");
        root.Add(row);
        using var projection = new TerminalGuiProjection();

        Project("Table { background: #0000ff; } Row { color: white; }", root, projection);

        projection.TryGetView(row, out var view).Should().BeTrue();
        view!.GetScheme().Normal.Background.Should().Be(new TgColor(0, 0, 255));
    }

    [Fact]
    public void A_translucent_color_blends_with_the_default_black_background()
    {
        var leaf = new RenderTestNode("Row", text: "x");
        using var projection = new TerminalGuiProjection();

        var view = Project("Row { color: #ffffff80; }", leaf, projection);

        view.GetScheme().Normal.Foreground.Should().Be(new TgColor(128, 128, 128));
        view!.GetScheme().Normal.Background.Should().Be(new TgColor(0, 0, 0));
    }
}
