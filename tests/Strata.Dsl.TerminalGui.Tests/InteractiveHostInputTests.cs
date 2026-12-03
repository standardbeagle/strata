using FluentAssertions;
using Strata.Core;
using Strata.Css;
using Strata.Dsl;
using Strata.Dsl.TerminalGui;
using Strata.Interaction;
using Strata.Render.TerminalGui;
using Terminal.Gui.Drawing;
using Terminal.Gui.Drivers;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using Xunit;

namespace Strata.Dsl.TerminalGui.Tests;

/// <summary>
/// The full-screen DSL host's input and binding seams, found broken by driving db-query.ps1 in a
/// real terminal: the bound query never showed, and Tab/Enter did nothing.
/// </summary>
public sealed class InteractiveHostInputTests
{
    [Fact]
    public void BindFieldValues_shows_the_store_value_in_a_bound_text_field()
    {
        var store = StrataStore.FromJson("""{ "query": "SELECT * FROM users", "n": 3 }""");
        var field = new StrataElement("TextField", attributes: new Dictionary<string, object?> { ["bind-value"] = "$.query" });
        var number = new StrataElement("TextField", attributes: new Dictionary<string, object?> { ["bind-value"] = "$.n" });
        var root = new StrataElement("Stack");
        root.Add(field);
        root.Add(number);

        StrataInteractiveHost.BindFieldValues(root, store.State);

        // Before: nothing copied the store into the field, so it started (and stayed) empty.
        StrataText.ForNode(field).Should().Be("SELECT * FROM users");
        StrataText.ForNode(number).Should().Be("3");
    }

    [Fact]
    public void A_store_write_reaches_the_field_but_a_rerender_does_not_clobber_typing()
    {
        var store = StrataStore.FromJson("""{ "query": "a" }""");
        var field = new StrataElement("TextField", attributes: new Dictionary<string, object?> { ["bind-value"] = "$.query" });
        var root = new StrataElement("Stack");
        root.Add(field);
        var props = Strata.Properties.Styling.StylingProperties.CreateRegistry();
        var sheet = new CssStylesheetParser(new CssSelectorLanguage(), props).Parse("TextField { color: red; }").Stylesheet;
        var cascade = new Cascade(props);
        using var projection = new TerminalGuiProjection { TextSelector = StrataText.ForNode };

        void Render()
        {
            StrataInteractiveHost.BindFieldValues(root, store.State);
            projection.Project(root, cascade.Compute(root, sheet));
        }

        Render();
        projection.TryGetView(field, out var projected).Should().BeTrue();
        var view = (TextField)projected!;
        view!.Text.Should().Be("a");

        // The user types; nothing writes it back (no bind handler in this test). An unrelated
        // re-render must leave the typed text alone.
        view.Text = "typed";
        Render();
        view.Text.Should().Be("typed");

        // A store write is new data: it replaces the field's text.
        store.Set("$.query", "from store");
        Render();
        view.Text.Should().Be("from store");
    }

    [Fact]
    public void RouteKey_consumes_only_keys_a_command_binding_used()
    {
        var props = InteractionProperties.CreateRegistry();
        var sheet = new CssStylesheetParser(new CssSelectorLanguage(), props)
            .Parse("Stack { command: \"refresh\" when \"key.r\"; }").Stylesheet;
        var root = new StrataElement("Stack");
        var registry = new CommandRegistry();
        var refreshed = 0;
        registry.Register("refresh", _ => refreshed++);
        using var input = new TerminalGuiInputSource();
        using var interaction = new InteractionHost(input, registry);
        interaction.Reconcile(root, new Cascade(props).Compute(root, sheet));

        // Before: every mappable key was marked handled, so Terminal.Gui never saw Tab or Enter.
        StrataInteractiveHost.RouteKey(new Key(KeyCode.Tab), input, interaction).Should().BeFalse();
        StrataInteractiveHost.RouteKey(new Key(KeyCode.Enter), input, interaction).Should().BeFalse();
        StrataInteractiveHost.RouteKey(new Key(KeyCode.X), input, interaction).Should().BeFalse();
        StrataInteractiveHost.RouteKey(new Key(KeyCode.R), input, interaction).Should().BeTrue();
        refreshed.Should().Be(1);
    }
}
