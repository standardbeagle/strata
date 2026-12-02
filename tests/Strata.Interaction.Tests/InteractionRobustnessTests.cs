using System.Runtime.CompilerServices;
using Strata.Core;
using Strata.Css;

namespace Strata.Interaction.Tests;

/// <summary>
/// The interaction layer under change: handlers that mutate the tree, nodes removed while an event
/// is being dispatched, what a long-lived subscription keeps alive, and deep trees. Leaks are checked
/// with weak references and forced collections, never with timing.
/// </summary>
public sealed class InteractionRobustnessTests
{
    private static (Cascade Cascade, IStylesheet Sheet) Build(string css)
    {
        var props = InteractionProperties.CreateRegistry();
        return (new Cascade(props), new CssStylesheetParser(new CssSelectorLanguage(), props).Parse(css).Stylesheet);
    }

    [Fact]
    public void Handler_receives_the_latest_cascade_not_the_one_its_subscription_started_under()
    {
        // The binding sits on a container whose matched rules never change, so its subscription
        // survives every reconcile. Before: the closure captured the first cascade forever.
        var table = new InteractionTestNode("Table");
        var (cascade, sheet) = Build("Table { command: \"x\" when \"key.j\"; }");

        ICascadeResult? seen = null;
        var registry = new CommandRegistry();
        registry.Register("x", ctx => seen = ctx.Cascade);

        using var input = new InputSource();
        using var host = new InteractionHost(input, registry);
        host.Reconcile(table, cascade.Compute(table, sheet));
        var second = cascade.Compute(table, sheet);
        host.Reconcile(table, second);

        input.Push(new HostEvent.Key("key.j", default));

        seen.Should().BeSameAs(second);
    }

    [Fact]
    public void A_removed_node_is_not_kept_alive_by_a_surviving_subscription()
    {
        var (host, input, removed) = RemoveARowUnderALongLivedBinding();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        // Before: the container's subscription closed over the first cascade, which references the
        // removed row (and the whole old tree) for as long as the binding lives.
        removed.IsAlive.Should().BeFalse();
        host.ActiveSubscriptionCount.Should().Be(1);
        host.Dispose();
        input.Dispose();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (InteractionHost Host, InputSource Input, WeakReference Removed) RemoveARowUnderALongLivedBinding()
    {
        var table = new InteractionTestNode("Table");
        var row = new InteractionTestNode("Row", pseudoStates: new[] { "focused" });
        table.Add(row);
        var (cascade, sheet) = Build(
            "Table { command: \"down\" when \"key.j\"; } Row:focused { command: \"kill\" when \"key.k\"; }");

        var registry = new CommandRegistry();
        registry.Register("down", _ => { });
        registry.Register("kill", _ => { });

        var input = new InputSource();
        var host = new InteractionHost(input, registry);
        host.Reconcile(table, cascade.Compute(table, sheet));
        host.ActiveSubscriptionCount.Should().Be(2);

        table.Remove(row);
        host.Reconcile(table, cascade.Compute(table, sheet));
        return (host, input, new WeakReference(row));
    }

    [Fact]
    public void A_node_removed_by_an_earlier_handler_does_not_receive_the_same_event()
    {
        // Both rows bind key.d. Whichever row's handler runs first deletes the other row and
        // re-cascades while the event is still being dispatched; the deleted row's handler must not
        // run for that event.
        var list = new InteractionTestNode("List");
        var first = new InteractionTestNode("Row", id: "first");
        var second = new InteractionTestNode("Row", id: "second");
        list.Add(first).Add(second);
        var (cascade, sheet) = Build("Row { command: \"delete-next\" when \"key.d\"; }");

        var registry = new CommandRegistry();
        using var input = new InputSource();
        using var host = new InteractionHost(input, registry);
        var ran = new List<string?>();
        registry.Register("delete-next", ctx =>
        {
            ran.Add(ctx.Node.Id);
            var other = ctx.Node == first ? second : first;
            if (other.Parent is not null)
            {
                list.Remove(other);
                host.Reconcile(list, cascade.Compute(list, sheet));
            }
        });
        host.Reconcile(list, cascade.Compute(list, sheet));

        input.Push(new HostEvent.Key("key.d", default));

        ran.Should().ContainSingle();
        host.ActiveSubscriptionCount.Should().Be(1);
    }

    [Fact]
    public void One_keystroke_moves_focus_one_step_even_though_the_binding_follows_focus()
    {
        // Row:focused carries the binding, so each move unsubscribes the old row and subscribes the
        // new one mid-dispatch. The new subscription must not see the keystroke that created it.
        var table = new InteractionTestNode("Table");
        var rows = Enumerable.Range(0, 4).Select(i => new InteractionTestNode("Row", id: "r" + i)).ToList();
        foreach (var row in rows)
        {
            table.Add(row);
        }

        var (cascade, sheet) = Build("Row:focused { command: \"navigate-down\" when \"key.j\"; }");
        var registry = new CommandRegistry();
        using var input = new InputSource();
        using var host = new InteractionHost(input, registry);
        var focus = new FocusController(rows, _ => host.Reconcile(table, cascade.Compute(table, sheet)), initialFocus: 0);
        SampleCommands.RegisterNavigation(registry, focus);
        host.Reconcile(table, cascade.Compute(table, sheet));

        input.Push(new HostEvent.Key("key.j", default));
        focus.FocusedIndex.Should().Be(1);

        input.Push(new HostEvent.Key("key.j", default));
        focus.FocusedIndex.Should().Be(2);
        host.DispatchCount.Should().Be(2);
    }

    [Fact]
    public void Dispatch_count_reports_whether_any_binding_consumed_an_event()
    {
        var root = new InteractionTestNode("Row");
        var (cascade, sheet) = Build("Row { command: \"x\" when \"key.j\"; }");
        var registry = new CommandRegistry();
        registry.Register("x", _ => { });
        using var input = new InputSource();
        using var host = new InteractionHost(input, registry);
        host.Reconcile(root, cascade.Compute(root, sheet));

        input.Push(new HostEvent.Key("key.tab", default));
        host.DispatchCount.Should().Be(0);

        input.Push(new HostEvent.Key("key.j", default));
        host.DispatchCount.Should().Be(1);
    }

    [Fact]
    public void Reconcile_of_a_very_deep_tree_does_not_overflow_the_stack()
    {
        var root = new InteractionTestNode("N");
        var cursor = root;
        for (var i = 0; i < 20_000; i++)
        {
            var child = new InteractionTestNode("N");
            cursor.Add(child);
            cursor = child;
        }

        var leaf = new InteractionTestNode("Leaf");
        cursor.Add(leaf);
        var (cascade, sheet) = Build("Leaf { command: \"x\" when \"key.j\"; }");
        var registry = new CommandRegistry();
        var fired = 0;
        registry.Register("x", _ => fired++);

        Exception? error = null;
        var count = -1;
        var thread = new Thread(
            () =>
            {
                try
                {
                    using var input = new InputSource();
                    using var host = new InteractionHost(input, registry);
                    host.Reconcile(root, cascade.Compute(root, sheet));
                    count = host.ActiveSubscriptionCount;
                    input.Push(new HostEvent.Key("key.j", default));
                }
                catch (Exception ex)
                {
                    error = ex;
                }
            },
            maxStackSize: 256 * 1024);
        thread.Start();
        thread.Join();

        error.Should().BeNull();
        count.Should().Be(1);
        fired.Should().Be(1);
    }
}
