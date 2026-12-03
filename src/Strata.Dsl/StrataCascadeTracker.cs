namespace Strata.Dsl;

/// <summary>
/// Keeps a DSL tree's cascade current across repaints: the first <see cref="Refresh"/> runs a full
/// <see cref="ICascade.Compute"/>, and each later one an <see cref="ICascade.Update"/> with the
/// changes the root recorded since (<see cref="StrataElement.TakeChanges"/>), so a store write
/// that rebinds one element re-matches that element, not the whole tree. The live and interactive
/// hosts repaint through one of these.
/// </summary>
/// <remarks>
/// When the changes are not known (the root has a parent, or more piled up than the journal
/// keeps) the refresh is a full compute again. Either way the result equals a fresh compute on
/// the tree as it is now. Use one tracker per root: each <see cref="StrataElement.TakeChanges"/>
/// call drains the journal, so two trackers on one root would each miss the other's changes (and
/// fall back to nothing: <see cref="ICascade.Update"/> trusts the list it is given).
/// </remarks>
public sealed class StrataCascadeTracker
{
    private readonly ICascade _cascade;
    private readonly IStylesheet _stylesheet;
    private readonly StrataElement _root;

    /// <summary>Track the cascade of <paramref name="root"/>'s tree under <paramref name="stylesheet"/>.
    /// Nothing is computed until the first <see cref="Refresh"/>.</summary>
    /// <param name="cascade">The cascade engine.</param>
    /// <param name="stylesheet">The stylesheet, fixed for the tracker's life.</param>
    /// <param name="root">The tree's root element.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public StrataCascadeTracker(ICascade cascade, IStylesheet stylesheet, StrataElement root)
    {
        ArgumentNullException.ThrowIfNull(cascade);
        ArgumentNullException.ThrowIfNull(stylesheet);
        ArgumentNullException.ThrowIfNull(root);
        _cascade = cascade;
        _stylesheet = stylesheet;
        _root = root;
    }

    /// <summary>The latest result, or <see langword="null"/> before the first <see cref="Refresh"/>.</summary>
    public ICascadeResult? Current { get; private set; }

    /// <summary>How many refreshes ran a full <see cref="ICascade.Compute"/>.</summary>
    public int ComputeCount { get; private set; }

    /// <summary>How many refreshes ran an incremental <see cref="ICascade.Update"/>.</summary>
    public int UpdateCount { get; private set; }

    /// <summary>Bring <see cref="Current"/> up to date with the tree and return it.</summary>
    /// <returns>The new <see cref="Current"/>.</returns>
    public ICascadeResult Refresh()
    {
        var changes = _root.TakeChanges();
        if (Current is null || changes is null)
        {
            Current = _cascade.Compute(_root, _stylesheet);
            ComputeCount++;
        }
        else
        {
            Current = _cascade.Update(Current, changes);
            UpdateCount++;
        }

        return Current;
    }
}
