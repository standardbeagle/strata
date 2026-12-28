using System.Collections;
using Strata.Interaction;

namespace Strata.Dsl;

/// <summary>
/// A mutable Strata element built by the PowerShell DSL. Implements <see cref="ITreeNode"/>
/// with reference identity so it stays stable across cascade runs, and exposes mutable class,
/// pseudo-state, and child collections so later sub-projects (focus, live state) can mutate it
/// in place.
/// </summary>
/// <remarks>
/// A root element (one with no parent) can record every mutation made anywhere in its tree as a
/// <see cref="TreeChange"/>, so a host can re-cascade with <see cref="ICascade.Update"/> instead
/// of a full <see cref="ICascade.Compute"/>; see <see cref="TakeChanges"/>. Not thread-safe:
/// build and mutate a tree on one thread, and do not mutate it while a cascade or projection
/// reads it.
/// </remarks>
public sealed class StrataElement : ITreeNode, IPseudoStateMutable
{
    private readonly List<StrataElement> _children = new();
    private readonly HashSet<string> _classes;
    private HashSet<string>? _boundClasses;
    private HashSet<string> _effectiveClasses;
    private readonly HashSet<string> _pseudoStates = new(StringComparer.Ordinal);
    private readonly Dictionary<string, object?> _attributes;

    // Set on a root once a host calls TakeChanges: every later mutation in the tree is appended.
    private List<TreeChange>? _journal;
    private bool _journalOverflowed;

    /// <summary>
    /// The most changes <see cref="TakeChanges"/> keeps between two calls. Past it the journal
    /// stops recording and the next call returns <see langword="null"/> (recompute everything), so
    /// a tree nobody drains does not grow without bound.
    /// </summary>
    internal const int MaxJournalLength = 4096;

    /// <summary>Create an element with a kind and optional id, classes, and attributes.</summary>
    /// <param name="kind">The element kind, matched by CSS type selectors.</param>
    /// <param name="id">The element id, or <see langword="null"/> for none (kept as given).</param>
    /// <param name="classes">Static class names (blank ones are dropped), or <see langword="null"/>.</param>
    /// <param name="attributes">Initial attributes, copied with ordinal keys, or <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="kind"/> is <see langword="null"/>.</exception>
    public StrataElement(
        string kind,
        string? id = null,
        IEnumerable<string>? classes = null,
        IDictionary<string, object?>? attributes = null)
    {
        Kind = kind ?? throw new ArgumentNullException(nameof(kind));
        Id = id;
        _classes = classes is null
            ? new HashSet<string>(StringComparer.Ordinal)
            : new HashSet<string>(
                classes.Where(c => !string.IsNullOrWhiteSpace(c)),
                StringComparer.Ordinal);
        _effectiveClasses = _classes;
        _attributes = attributes is null
            ? new Dictionary<string, object?>(StringComparer.Ordinal)
            : new Dictionary<string, object?>(attributes, StringComparer.Ordinal);
    }

    /// <inheritdoc />
    public string Kind { get; }

    /// <inheritdoc />
    public string? Id { get; }

    /// <inheritdoc />
    public IReadOnlySet<string> Classes => _effectiveClasses;

    /// <inheritdoc />
    public IReadOnlySet<string> PseudoStates => _pseudoStates;

    /// <inheritdoc />
    public ITreeNode? Parent { get; private set; }

    /// <inheritdoc />
    public IEnumerable<ITreeNode> Children => _children;

    /// <inheritdoc />
    public object? Underlying => null;

    /// <inheritdoc />
    public bool TryGetAttribute(string name, out object? value)
        => _attributes.TryGetValue(name, out value);

    /// <summary>Append <paramref name="child"/> and set its parent to this element, recording an
    /// insertion in the root's change journal. A child that already has a parent is moved, as the
    /// DOM's <c>appendChild</c> does: it is removed from its old parent first (a removal in that
    /// tree's journal), so it is never listed under two parents. Adding a child of this element
    /// again moves it to the end.</summary>
    /// <param name="child">The element to append.</param>
    /// <returns>This element, to allow fluent chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="child"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException"><paramref name="child"/> is this element or one
    /// of its ancestors (the tree would become a cycle).</exception>
    public StrataElement Add(StrataElement child)
    {
        ArgumentNullException.ThrowIfNull(child);
        for (StrataElement? at = this; at is not null; at = at.Parent as StrataElement)
        {
            if (ReferenceEquals(at, child))
            {
                throw new InvalidOperationException(
                    $"Cannot add element '{child.Kind}' under itself or one of its descendants.");
            }
        }

        if (child.Parent is StrataElement oldParent)
        {
            oldParent._children.Remove(child);
            oldParent.Record(new TreeChange.Removed(child));
        }

        var previous = _children.Count > 0 ? _children[^1] : null;
        child.Parent = this;

        // The child's subtree is now part of this tree; its own journal (if it was a root a host
        // tracked) is covered by the insertion.
        child._journal = null;
        child._journalOverflowed = false;
        _children.Add(child);
        Record(new TreeChange.Inserted(child, previous));
        return this;
    }

    /// <summary>
    /// Set or replace an attribute in place. Data binding writes resolved values here. Writing a
    /// value equal to the current one (arrays compared element by element) is not a change.
    /// </summary>
    /// <param name="name">The attribute name (ordinal).</param>
    /// <param name="value">The new value; <see langword="null"/> is stored as a value, not a removal.</param>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is <see langword="null"/>.</exception>
    public void SetAttribute(string name, object? value)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (_attributes.TryGetValue(name, out var current)
            && StructuralComparisons.StructuralEqualityComparer.Equals(current, value))
        {
            return;
        }

        _attributes[name] = value;
        Record(new TreeChange.AttributeChanged(this, name));
    }

    /// <summary>
    /// The mutations made in this element's tree since the previous call, for
    /// <see cref="ICascade.Update"/>: inserted children, attribute writes that changed a value,
    /// class and pseudo-state changes, in the order they happened.
    /// </summary>
    /// <returns>
    /// The changes, or <see langword="null"/> when they are not known: on the first call (which
    /// starts recording), when this element has a parent (only a root records), or when more than
    /// <c>4096</c> changes piled up since the previous call. On <see langword="null"/>, run a full
    /// <see cref="ICascade.Compute"/>.
    /// </returns>
    public IReadOnlyList<TreeChange>? TakeChanges()
    {
        if (Parent is not null)
        {
            return null;
        }

        var taken = _journal is null || _journalOverflowed ? null : (IReadOnlyList<TreeChange>)_journal.ToArray();
        _journal ??= new List<TreeChange>();
        _journal.Clear();
        _journalOverflowed = false;
        return taken;
    }

    private void Record(TreeChange change)
    {
        var root = this;
        while (root.Parent is StrataElement parent)
        {
            root = parent;
        }

        if (root.Parent is not null || root._journal is null || root._journalOverflowed)
        {
            return;
        }

        if (root._journal.Count >= MaxJournalLength)
        {
            root._journal.Clear();
            root._journalOverflowed = true;
            return;
        }

        root._journal.Add(change);
    }

    /// <summary>
    /// Replace the data-bound class set (from a <c>bind-class</c> binding) while preserving the
    /// element's static classes. Re-cascading after this applies the matching <c>.class</c> rules,
    /// so a store value can drive styling (e.g. <c>.up</c> / <c>.down</c>). Each class that
    /// effectively appears or disappears is recorded as a change.
    /// </summary>
    /// <param name="tokens">The bound class names; blank ones are ignored, none clears the bound set.</param>
    /// <exception cref="ArgumentNullException"><paramref name="tokens"/> is <see langword="null"/>.</exception>
    public void SetBoundClasses(IEnumerable<string> tokens)
    {
        ArgumentNullException.ThrowIfNull(tokens);
        var before = _effectiveClasses;
        ApplyBoundClasses(tokens);
        foreach (var removed in before.Where(c => !_effectiveClasses.Contains(c)))
        {
            Record(new TreeChange.ClassChanged(this, removed, Added: false));
        }

        foreach (var added in _effectiveClasses.Where(c => !before.Contains(c)))
        {
            Record(new TreeChange.ClassChanged(this, added, Added: true));
        }
    }

    private void ApplyBoundClasses(IEnumerable<string> tokens)
    {
        _boundClasses ??= new HashSet<string>(StringComparer.Ordinal);
        _boundClasses.Clear();
        foreach (var token in tokens)
        {
            if (!string.IsNullOrWhiteSpace(token))
            {
                _boundClasses.Add(token);
            }
        }

        if (_boundClasses.Count == 0)
        {
            _effectiveClasses = _classes;
            return;
        }

        var combined = new HashSet<string>(_classes, StringComparer.Ordinal);
        combined.UnionWith(_boundClasses);
        _effectiveClasses = combined;
    }

    /// <inheritdoc />
    public bool AddPseudoState(string state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!_pseudoStates.Add(state))
        {
            return false;
        }

        Record(new TreeChange.PseudoStateChanged(this, state, Added: true));
        return true;
    }

    /// <inheritdoc />
    public bool RemovePseudoState(string state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!_pseudoStates.Remove(state))
        {
            return false;
        }

        Record(new TreeChange.PseudoStateChanged(this, state, Added: false));
        return true;
    }
}
