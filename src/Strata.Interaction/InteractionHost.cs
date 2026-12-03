using System.Reactive.Linq;

namespace Strata.Interaction;

/// <summary>
/// The selector-bound interaction dispatcher. Replaces the original imperative
/// <c>IBehavior.Attach</c>/<c>Detach</c> lifecycle (see <c>docs/05-interaction-redesign.md</c>)
/// with a subscription diff over selector-filtered <see cref="IObservable{T}"/> streams.
/// </summary>
/// <remarks>
/// <para>
/// On each <see cref="Reconcile"/> the host computes, for every node, the additive set of
/// <c>(command, event)</c> bindings the cascade resolved — collected from <em>all</em> matched
/// rules (not the single cascade winner), honoring the additive cascade semantics of the
/// <c>command:</c> property. It diffs that set, keyed by <c>(node, command, event)</c>, against
/// the previously active set:
/// </para>
/// <list type="bullet">
///   <item>A binding present only in the new set gets a fresh subscription.</item>
///   <item>A binding present only in the prior set has its subscription disposed.</item>
///   <item>A binding present in both is left untouched — its subscription is never re-created,
///         so identity is stable across re-cascade and no spurious re-fire occurs.</item>
/// </list>
/// <para>
/// Node identity stability rests on <see cref="ITreeNode"/> equality (reinforcing the Phase 0
/// design): the same logical node must compare equal across cascade runs for its subscriptions
/// to be preserved.
/// </para>
/// <para>
/// Not thread-safe. Call <see cref="Reconcile"/> and push input on one thread (the host's UI or
/// input thread): handlers run synchronously on the thread that pushes the event, and may
/// themselves re-cascade and call <see cref="Reconcile"/>.
/// </para>
/// </remarks>
public sealed class InteractionHost : IDisposable
{
    private readonly IInputSource _input;
    private readonly ICommandRegistry _commands;

    // Active subscriptions keyed by (node, command, event). The value is the live IDisposable
    // from the System.Reactive subscription that routes matching events to the handler.
    private readonly Dictionary<SubscriptionKey, IDisposable> _active = new();

    // The cascade of the latest Reconcile. Handlers always see this one, not the cascade that was
    // current when their subscription was created: a long-lived subscription (a binding on a
    // container that never changes) would otherwise hand out an ever older result, and keep that
    // result, and every node it references, alive after the tree moved on.
    private ICascadeResult? _cascade;

    private bool _disposed;

    /// <summary>Create an interaction host bound to an input source and command registry. It has no
    /// subscriptions until the first <see cref="Reconcile"/>.</summary>
    /// <param name="input">The event stream bindings subscribe to.</param>
    /// <param name="commands">Resolves a binding's command name to its handler at dispatch time;
    /// a command with no registered handler is ignored.</param>
    /// <exception cref="ArgumentNullException"><paramref name="input"/> or <paramref name="commands"/>
    /// is <see langword="null"/>.</exception>
    public InteractionHost(IInputSource input, ICommandRegistry commands)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(commands);
        _input = input;
        _commands = commands;
    }

    /// <summary>The number of currently active <c>(node, command, event)</c> subscriptions.</summary>
    public int ActiveSubscriptionCount => _active.Count;

    /// <summary>
    /// How many times a command handler has been invoked. A host compares it before and after
    /// pushing an input event to learn whether any binding consumed the event, e.g. to leave an
    /// unbound key to the UI toolkit (Tab navigation, typing) instead of swallowing it.
    /// </summary>
    public long DispatchCount { get; private set; }

    /// <summary>
    /// Diff the active subscription set against the command bindings the cascade resolved for the
    /// tree rooted at <paramref name="root"/>, adding and disposing subscriptions accordingly.
    /// Call after each (re-)cascade and on hot reload. Handlers fired afterwards receive
    /// <paramref name="cascade"/> in their <see cref="CommandContext"/>.
    /// </summary>
    /// <param name="root">The root of the tree the cascade was computed for.</param>
    /// <param name="cascade">The cascade to read <c>command:</c> bindings from (every matched rule
    /// contributes).</param>
    /// <exception cref="ObjectDisposedException">The host has been disposed.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="root"/> or <paramref name="cascade"/>
    /// is <see langword="null"/>.</exception>
    public void Reconcile(ITreeNode root, ICascadeResult cascade)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(cascade);

        _cascade = cascade;

        var desired = new HashSet<SubscriptionKey>();
        CollectBindings(root, cascade, desired);

        // Add subscriptions for bindings that appeared.
        foreach (var key in desired)
        {
            if (!_active.ContainsKey(key))
            {
                _active[key] = Subscribe(key);
            }
        }

        // Dispose subscriptions for bindings that disappeared. Detach (dispose) completes before
        // any subsequent attach for the same node on a later reconcile, satisfying the
        // detach-before-re-attach ordering requirement.
        var stale = new List<SubscriptionKey>();
        foreach (var key in _active.Keys)
        {
            if (!desired.Contains(key))
            {
                stale.Add(key);
            }
        }

        foreach (var key in stale)
        {
            _active[key].Dispose();
            _active.Remove(key);
        }
    }

    private static void CollectBindings(
        ITreeNode root,
        ICascadeResult cascade,
        HashSet<SubscriptionKey> into)
    {
        // Iterative: tree depth must never become stack depth (the cascade itself walks deep trees
        // iteratively, so a recursive walk here would be the first thing to overflow).
        var pending = new Stack<ITreeNode>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            CollectNodeBindings(node, cascade, into);
            foreach (var child in node.Children)
            {
                pending.Push(child);
            }
        }
    }

    private static void CollectNodeBindings(ITreeNode node, ICascadeResult cascade, HashSet<SubscriptionKey> into)
    {
        // Additive: every matched rule that declares `command:` contributes. The cascade's single
        // winner is deliberately bypassed here — multiple rules accumulate, none overrides.
        foreach (var application in cascade.GetMatchedRules(node))
        {
            foreach (var declaration in application.Rule.Declarations)
            {
                if (!string.Equals(
                        declaration.Property,
                        CommandPropertyDescriptor.PropertyName,
                        StringComparison.Ordinal))
                {
                    continue;
                }

                if (declaration.Value is not CommandValue value)
                {
                    continue;
                }

                foreach (var binding in value.Bindings)
                {
                    into.Add(new SubscriptionKey(node, binding.Command, binding.Event));
                }
            }
        }
    }

    private IDisposable Subscribe(SubscriptionKey key)
    {
        return _input.Events
            .Where(e => string.Equals(e.Name, key.Event, StringComparison.Ordinal))
            .Subscribe(e => Dispatch(key, e));
    }

    private void Dispatch(SubscriptionKey key, HostEvent hostEvent)
    {
        // A subscription disposed during this very event (an earlier handler re-cascaded and the
        // binding went away) can still be called once by the subject's snapshot; skip it.
        if (_disposed || !_active.ContainsKey(key))
        {
            return;
        }

        if (_commands.TryGet(key.Command, out var handler))
        {
            DispatchCount++;
            handler(new CommandContext(key.Node, hostEvent, _cascade!));
        }
    }

    /// <summary>Dispose every active subscription. Later calls do nothing; <see cref="Reconcile"/>
    /// then throws. Does not dispose the input source.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        foreach (var subscription in _active.Values)
        {
            subscription.Dispose();
        }

        _active.Clear();
        _cascade = null;
        _disposed = true;
    }

    private readonly record struct SubscriptionKey(ITreeNode Node, string Command, string Event);
}
