using Strata.Core;
using Strata.Css;
using Strata.Properties.Styling;
using Terminal.Gui.Drawing;
using Terminal.Gui.Drivers;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Strata.Render.TerminalGui.Tests;

/// <summary>
/// Projection behaviour found by running the samples in a real terminal: data text mangled by the
/// hotkey marker, static text stealing focus, a half-inverted focus row, and views left behind when
/// the tree changes shape.
/// </summary>
public sealed class TerminalGuiRobustnessTests
{
    private static ICascadeResult Compute(ITreeNode root, string css)
    {
        var props = StylingProperties.CreateRegistry();
        var sheet = new CssStylesheetParser(new CssSelectorLanguage(), props).Parse(css).Stylesheet;
        return new Cascade(props).Compute(root, sheet);
    }

    [Fact]
    public void Underscores_in_projected_text_and_titles_are_not_hotkey_markers()
    {
        // Before: "snake_case_name" drew as "snakecase_name" with 'c' underlined, "my_button" as
        // "mybutton" (captured from a pty run of the projection).
        var root = new RenderTestNode("Root")
            .Add(new RenderTestNode("Row", text: "snake_case_name"))
            .Add(new RenderTestNode("Button", text: "my_button"))
            .Add(new RenderTestNode("Dialog", attributes: new Dictionary<string, object?> { ["Title"] = "my_dialog" })
                .Add(new RenderTestNode("Row", text: "body")));
        using var projection = new TerminalGuiProjection();

        var view = projection.Project(root, Compute(root, "Row { color: red; }"));

        foreach (var sub in view.SubViews)
        {
            sub.HotKey.Should().Be(Key.Empty, $"'{sub.Text}{sub.Title}' is data, not a hotkey label");
        }

        view.SubViews.ElementAt(0).Text.Should().Be("snake_case_name");
    }

    [Fact]
    public void Static_text_does_not_take_focus_by_default_but_controls_do()
    {
        var root = new RenderTestNode("Root")
            .Add(new RenderTestNode("Heading", text: "DB Query"))
            .Add(new RenderTestNode("TextField", text: "SELECT 1"))
            .Add(new RenderTestNode("Button", text: "Run"));
        using var projection = new TerminalGuiProjection();

        var view = projection.Project(root, Compute(root, "Heading { color: red; }"));

        // Before: every leaf was focusable, so a heading started focused and Tab stopped on it.
        view.SubViews.ElementAt(0).CanFocus.Should().BeFalse();
        view.SubViews.ElementAt(1).CanFocus.Should().BeTrue();
        view.SubViews.ElementAt(2).CanFocus.Should().BeTrue();
    }

    [Fact]
    public void Focusable_predicate_opts_plain_rows_into_focus()
    {
        var root = new RenderTestNode("Table")
            .Add(new RenderTestNode("Row", text: "a"))
            .Add(new RenderTestNode("Row", text: "b"));
        using var projection = new TerminalGuiProjection { Focusable = n => n.Kind == "Row" };

        var view = projection.Project(root, Compute(root, "Row { color: red; }"));

        view.SubViews.Should().OnlyContain(v => v.CanFocus);
    }

    [Fact]
    public void A_focused_node_draws_its_whole_row_in_the_cascaded_focus_colors()
    {
        // Before: Focus was always Normal inverted. On a :focused row that inverted the stylesheet's
        // own focus colors, so the text drew bright cyan on black (SGR 96;40) and the rest of the
        // row black on bright cyan (30;106), captured from the Show-Processes sample.
        var row = new RenderTestNode("Row", text: "chrome");
        row.AddPseudoState("focused");
        var plain = new RenderTestNode("Row", text: "vim");
        var root = new RenderTestNode("Table").Add(row).Add(plain);
        using var projection = new TerminalGuiProjection();

        projection.Project(
            root,
            Compute(root, "Row { color: white; } Row:focused { color: black; background: brightcyan; }"));

        projection.TryGetView(row, out var focusedView).Should().BeTrue();
        focusedView!.GetScheme().Focus.Should().Be(focusedView.GetScheme().Normal);
        focusedView.GetScheme().Normal.Background.Should().Be(new Terminal.Gui.Drawing.Color(85, 255, 255));

        // A row the stylesheet does not consider focused still gets a visible Terminal.Gui focus.
        projection.TryGetView(plain, out var plainView).Should().BeTrue();
        plainView!.GetScheme().Focus.Foreground.Should().Be(plainView.GetScheme().Normal.Background);
        plainView.GetScheme().Focus.Background.Should().Be(plainView.GetScheme().Normal.Foreground);
    }

    [Fact]
    public void A_node_moved_to_another_parent_moves_its_view()
    {
        var left = new RenderTestNode("Pane", id: "left");
        var right = new RenderTestNode("Pane", id: "right");
        var item = new RenderTestNode("Row", text: "item");
        left.Add(item).Add(new RenderTestNode("Row", text: "stays"));
        right.Add(new RenderTestNode("Row", text: "other"));
        var root = new RenderTestNode("Root").Add(left).Add(right);
        const string css = "Row { color: red; }";
        using var projection = new TerminalGuiProjection();
        projection.Project(root, Compute(root, css));
        projection.TryGetView(item, out var itemView).Should().BeTrue();

        left.Remove(item);
        right.Add(item);
        projection.Project(root, Compute(root, css));

        // Before: the view stayed under the old parent, drawn in the wrong pane.
        projection.TryGetView(right, out var rightView).Should().BeTrue();
        projection.TryGetView(item, out var after).Should().BeTrue();
        after.Should().BeSameAs(itemView, "moving keeps the view (and its state)");
        after!.SuperView.Should().BeSameAs(rightView);
        projection.TryGetView(left, out var leftView).Should().BeTrue();
        leftView!.SubViews.Should().NotContain(itemView!);
    }

    [Fact]
    public void A_leaf_that_gains_children_becomes_a_container_view()
    {
        var group = new RenderTestNode("Group", text: "empty for now");
        var root = new RenderTestNode("Root").Add(group);
        const string css = "Row { color: red; }";
        using var projection = new TerminalGuiProjection();
        projection.Project(root, Compute(root, css));
        projection.TryGetView(group, out var before).Should().BeTrue();
        before.Should().BeOfType<Label>();

        var child = new RenderTestNode("Row", text: "now a child");
        group.Add(child);
        projection.Project(root, Compute(root, css));

        // Before: the Label stayed, kept its stale text, and the child view was added inside it.
        projection.TryGetView(group, out var after).Should().BeTrue();
        after.Should().NotBeOfType<Label>();
        projection.TryGetView(child, out var childView).Should().BeTrue();
        childView!.SuperView.Should().BeSameAs(after);
        projection.TryGetView(root, out var rootView).Should().BeTrue();
        rootView!.SubViews.Should().ContainSingle().Which.Should().BeSameAs(after);
        projection.LiveViewCount.Should().Be(3);

        // And back: the children go away, the node is a leaf again.
        group.Remove(child);
        projection.Project(root, Compute(root, css));
        projection.TryGetView(group, out var leafAgain).Should().BeTrue();
        leafAgain.Should().BeOfType<Label>();
        leafAgain!.Text.Should().Be("empty for now");
        projection.LiveViewCount.Should().Be(2);
    }

    [Fact]
    public void Removing_a_subtree_disposes_each_view_once()
    {
        var group = new RenderTestNode("Group")
            .Add(new RenderTestNode("Row", text: "a"))
            .Add(new RenderTestNode("Row", text: "b"));
        var root = new RenderTestNode("Root").Add(group).Add(new RenderTestNode("Row", text: "kept"));
        const string css = "Row { color: red; }";
        using var projection = new TerminalGuiProjection();
        projection.Project(root, Compute(root, css));

        root.Remove(group);
        var act = () => projection.Project(root, Compute(root, css));

        act.Should().NotThrow();
        projection.LiveViewCount.Should().Be(2);
    }
}
