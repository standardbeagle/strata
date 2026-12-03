using FluentAssertions;
using Strata.Dsl;
using Strata.Dsl.TerminalGui;
using System.Collections.ObjectModel;
using Strata.Interaction;
using Terminal.Gui.Views;
using Xunit;

namespace Strata.Dsl.TerminalGui.Tests;

public sealed class HostWiringTests
{
    [Fact]
    public void BindListItems_copies_a_bound_array_into_the_items_attribute()
    {
        var store = StrataStore.FromJson("""{ "rows": ["a", "b", "c"] }""");
        var list = new StrataElement("List", attributes: new Dictionary<string, object?> { ["bind-data"] = "$.rows" });
        var root = new StrataElement("Stack");
        root.Add(list);

        StrataInteractiveHost.BindListItems(root, store.State);

        list.TryGetAttribute("items", out var items).Should().BeTrue();
        ((IEnumerable<object?>)items!).Select(i => i?.ToString()).Should().Equal("a", "b", "c");
    }

    [Fact]
    public void SelectedItem_is_the_item_on_the_selected_row()
    {
        // Terminal.Gui 2.x dropped ListView.OpenSelectedItem (which carried the item); an accepted
        // list hands its handler the item on the selected row instead.
        using var list = new ListView();
        list.SetSource(new ObservableCollection<string>(["alpha", "beta"]));

        list.SelectedItem = 1;
        StrataInteractiveHost.SelectedItem(list).Should().Be("beta");

        list.SelectedItem = null;
        StrataInteractiveHost.SelectedItem(list).Should().BeNull();
    }

    [Fact]
    public void WriteFieldValue_sets_store_at_bind_value_path()
    {
        var store = StrataStore.FromJson("""{ "query": "" }""");
        var field = new StrataElement("TextField", attributes: new Dictionary<string, object?> { ["bind-value"] = "$.query" });

        StrataInteractiveHost.WriteFieldValue(field, store, "SELECT 1");

        store.State["query"]!.GetValue<string>().Should().Be("SELECT 1");
    }

    [Fact]
    public void WriteFieldValue_noop_without_bind_value()
    {
        var store = StrataStore.FromJson("{}");
        var field = new StrataElement("TextField");

        var act = () => StrataInteractiveHost.WriteFieldValue(field, store, "x");

        act.Should().NotThrow();
        store.State.Should().BeEmpty();
    }

    [Fact]
    public void MakeCommandHandler_invokes_dispatcher_with_cmd_prefixed_id_and_focused_element()
    {
        var store = StrataStore.FromJson("{}");
        var root = new StrataElement("Stack");
        var focused = new StrataElement("Button");
        string? gotId = null;
        StrataUiEvent? gotEvent = null;
        Action<string, StrataUiEvent> invoke = (id, ev) => { gotId = id; gotEvent = ev; };

        var handler = StrataInteractiveHost.MakeCommandHandler("run-query", store, root, invoke);
        handler(new CommandContext(focused, new HostEvent.Custom("custom.x", null), null!));

        gotId.Should().Be("cmd:run-query");
        gotEvent!.Element.Should().BeSameAs(focused);
        gotEvent.Store.Should().BeSameAs(store);
    }
}
