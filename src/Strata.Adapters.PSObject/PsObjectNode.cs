using System.Collections.Concurrent;
using System.Management.Automation;
using System.Runtime.CompilerServices;

namespace Strata.Adapters.PSObject;

/// <summary>
/// <see cref="ITreeNode"/> wrapping a PowerShell <see cref="System.Management.Automation.PSObject"/>.
/// </summary>
/// <remarks>
/// Identity: a node is one position in the tree. The adapter caches a root wrapper per
/// <see cref="System.Management.Automation.PSObject"/> (via
/// <see cref="ConditionalWeakTable{TKey,TValue}"/>) and each child wrapper per (parent,
/// PSObject, occurrence), so repeated enumeration returns the same instances and reference
/// equality of the wrapper is sufficient. The same PSObject listed twice is two nodes.
///
/// <para>Kind / Id / Classes / PseudoStates are resolved by the
/// <see cref="PsObjectTreeAdapter"/> using caller-configured selector delegates; the
/// node is the immutable cached result of those resolutions.</para>
///
/// <para>Thread-safe: enumerating <see cref="Children"/> creates and caches child wrappers, and
/// several threads enumerating at once get the same wrappers (see
/// <see cref="PsObjectTreeAdapter"/> for what that asks of the hooks).</para>
/// </remarks>
public sealed class PsObjectNode : ITreeNode, IKindHierarchy
{
    internal PsObjectNode(
        global::System.Management.Automation.PSObject source,
        PsObjectTreeAdapter adapter,
        PsObjectNode? parent,
        string kind,
        IReadOnlyList<string> kindHierarchy,
        string? id,
        IReadOnlySet<string> classes,
        IReadOnlySet<string> pseudoStates)
    {
        Source = source;
        _adapter = adapter;
        Parent = parent;
        Depth = parent is null ? 0 : parent.Depth + 1;
        Kind = kind;
        KindHierarchy = kindHierarchy;
        Id = id;
        Classes = classes;
        PseudoStates = pseudoStates;
    }

    private readonly PsObjectTreeAdapter _adapter;

    /// <summary>Edges from the root wrapper (the root is 0).</summary>
    internal int Depth { get; }
    private ConcurrentDictionary<(global::System.Management.Automation.PSObject Source, int Occurrence), PsObjectNode>? _children;

    /// <summary>The cached wrapper for the <paramref name="occurrence"/>-th listing of <paramref name="child"/> under this node.</summary>
    internal PsObjectNode ChildWrapper(global::System.Management.Automation.PSObject child, int occurrence, Func<PsObjectNode> create)
    {
        var children = Volatile.Read(ref _children);
        if (children is null)
        {
            Interlocked.CompareExchange(ref _children, new(ChildKeyComparer.Instance), null);
            children = _children;
        }

        // GetOrAdd may run create twice on a race; only one result is stored and returned to both.
        return children.GetOrAdd((child, occurrence), static (_, make) => make(), create);
    }

    private sealed class ChildKeyComparer : IEqualityComparer<(global::System.Management.Automation.PSObject Source, int Occurrence)>
    {
        public static readonly ChildKeyComparer Instance = new();

        public bool Equals((global::System.Management.Automation.PSObject Source, int Occurrence) x, (global::System.Management.Automation.PSObject Source, int Occurrence) y)
            => ReferenceEquals(x.Source, y.Source) && x.Occurrence == y.Occurrence;

        public int GetHashCode((global::System.Management.Automation.PSObject Source, int Occurrence) obj)
            => HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj.Source), obj.Occurrence);
    }

    /// <summary>The wrapped <see cref="System.Management.Automation.PSObject"/>.</summary>
    public global::System.Management.Automation.PSObject Source { get; }

    /// <inheritdoc/>
    public string Kind { get; }

    /// <inheritdoc/>
    public IReadOnlyList<string> KindHierarchy { get; }

    /// <inheritdoc/>
    public string? Id { get; }

    /// <inheritdoc/>
    public IReadOnlySet<string> Classes { get; }

    /// <inheritdoc/>
    public IReadOnlySet<string> PseudoStates { get; }

    /// <inheritdoc/>
    public ITreeNode? Parent { get; }

    /// <inheritdoc/>
    public IEnumerable<ITreeNode> Children => _adapter.EnumerateChildren(this);

    /// <inheritdoc/>
    public object? Underlying => Source.BaseObject;

    /// <inheritdoc/>
    /// <remarks>
    /// A dictionary's keys are attributes (<c>@{ Cpu = 71 }</c> matches <c>[Cpu &gt; 50]</c>), and a key
    /// shadows a property of the same name, as <c>$h.Count</c> does in PowerShell. A property whose
    /// getter throws (a ScriptProperty, a disposed object) is reported as absent instead of failing
    /// the match.
    /// </remarks>
    public bool TryGetAttribute(string name, out object? value)
    {
        ArgumentNullException.ThrowIfNull(name);
        return PsObjectTreeAdapter.TryReadMember(Source, name, out value);
    }
}

internal sealed class EmptyStringSet : IReadOnlySet<string>
{
    public static readonly EmptyStringSet Instance = new();

    private EmptyStringSet() { }

    public int Count => 0;

    public bool Contains(string item) => false;

    public IEnumerator<string> GetEnumerator() => System.Linq.Enumerable.Empty<string>().GetEnumerator();

    public bool IsProperSubsetOf(IEnumerable<string> other) => other?.Any() ?? false;

    public bool IsProperSupersetOf(IEnumerable<string> other) => false;

    public bool IsSubsetOf(IEnumerable<string> other) => true;

    public bool IsSupersetOf(IEnumerable<string> other) => !(other?.Any() ?? false);

    public bool Overlaps(IEnumerable<string> other) => false;

    public bool SetEquals(IEnumerable<string> other) => !(other?.Any() ?? false);

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
