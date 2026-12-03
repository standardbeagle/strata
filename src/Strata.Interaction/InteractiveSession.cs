using Strata.Core;

namespace Strata.Interaction;

/// <summary>
/// The <c>Format-Styled -Interactive</c> entry point: wires an <see cref="IInputSource"/> through
/// the <see cref="InteractionHost"/> dispatcher into a cascade re-evaluation loop, so that a
/// pseudo-state change made by a command handler (focus move, selection toggle) re-styles the
/// affected nodes.
/// </summary>
/// <remarks>
/// <para>
/// The loop is: input event → dispatcher → command handler mutates a node's pseudo-state via a
/// controller → the controller's change sink calls <see cref="OnPseudoStateChanged"/> → the
/// session re-cascades and re-reconciles the host. The construction pass is a full
/// <see cref="ICascade.Compute"/>; every later pass is an incremental
/// <see cref="ICascade.Update"/> with the one change the controller reported, so a focus move
/// re-matches only the nodes the stylesheet's selectors say it can affect (with
/// <see cref="Strata.Core.Cascade"/>, the node itself and, for sibling or descendant selectors, its
/// neighbours). The result equals a fresh <see cref="ICascade.Compute"/> on the changed tree.
/// </para>
/// <para>
/// Per the Phase 6 re-scope, the input source here is programmatic: the host (or a test harness)
/// pushes <see cref="HostEvent"/>s into the <see cref="Input"/> source. The live terminal raw-mode
/// input layer that feeds real keystrokes is deferred to Phase 7
/// (<c>docs/05-interaction-redesign.md</c> / task re-scope).
/// </para>
/// <para>
/// Not thread-safe: push input, and report changes, on one thread. <see cref="Recascaded"/> is
/// raised on that thread.
/// </para>
/// </remarks>
public sealed class InteractiveSession : IDisposable
{
    private readonly ICascade _cascade;
    private readonly IStylesheet _stylesheet;
    private readonly ITreeNode _root;
    private readonly InteractionHost _host;
    private bool _disposed;

    /// <summary>
    /// Create an interactive session over a tree, stylesheet, input source, and command registry.
    /// Computes the initial cascade and reconciles the dispatcher immediately.
    /// </summary>
    /// <param name="cascade">The cascade engine used for the initial compute and every update.</param>
    /// <param name="stylesheet">The stylesheet, fixed for the session's life.</param>
    /// <param name="root">The tree's root. Pseudo-state changes must be made to this tree.</param>
    /// <param name="input">The input source command bindings subscribe to.</param>
    /// <param name="commands">The registry command bindings are resolved in.</param>
    /// <exception cref="ArgumentNullException">Any argument is <see langword="null"/>.</exception>
    public InteractiveSession(
        ICascade cascade,
        IStylesheet stylesheet,
        ITreeNode root,
        IInputSource input,
        ICommandRegistry commands)
    {
        ArgumentNullException.ThrowIfNull(cascade);
        ArgumentNullException.ThrowIfNull(stylesheet);
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(commands);

        _cascade = cascade;
        _stylesheet = stylesheet;
        _root = root;
        Input = input;
        _host = new InteractionHost(input, commands);

        Cascade = _cascade.Compute(_root, _stylesheet);
        _host.Reconcile(_root, Cascade);
    }

    /// <summary>The programmatic input source this session dispatches from.</summary>
    public IInputSource Input { get; }

    /// <summary>The most recent cascade result, refreshed on every re-cascade.</summary>
    public ICascadeResult Cascade { get; private set; }

    /// <summary>
    /// The number of re-cascade passes since construction: one per pseudo-state change reported
    /// to <see cref="OnPseudoStateChanged"/>. The construction pass is not counted. Each pass is an
    /// <see cref="ICascade.Update"/>; whether the engine re-matched part of the tree or fell back to
    /// a full recompute (a <c>:has()</c> rule, a caller-registered pseudo-class) does not change the
    /// count.
    /// </summary>
    public int RecascadeCount { get; private set; }

    /// <summary>
    /// Raised after each re-cascade with the fresh result, so a projection can repaint. The
    /// argument is the same instance as <see cref="Cascade"/>.
    /// </summary>
    public event Action<ICascadeResult>? Recascaded;

    /// <summary>
    /// The change sink to hand to <see cref="FocusController"/> / <see cref="SelectionController"/>.
    /// Each pseudo-state change drives one re-cascade-and-reconcile pass: an
    /// <see cref="ICascade.Update"/> of the previous result with <paramref name="change"/>, which
    /// must describe a mutation already applied to the session's tree (the controllers report after
    /// mutating).
    /// </summary>
    /// <param name="change">The change already applied to the tree.</param>
    /// <exception cref="ObjectDisposedException">The session has been disposed.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="change"/> is <see langword="null"/>.</exception>
    public void OnPseudoStateChanged(TreeChange change)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(change);
        Recascade(change);
    }

    private void Recascade(TreeChange change)
    {
        Cascade = _cascade.Update(Cascade, [change]);
        RecascadeCount++;
        _host.Reconcile(_root, Cascade);
        Recascaded?.Invoke(Cascade);
    }

    /// <summary>Dispose the underlying dispatcher and its subscriptions. Later calls do nothing.
    /// The input source is not disposed.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _host.Dispose();
        _disposed = true;
    }
}
