namespace Strata;

/// <summary>
/// A per-thread cache of structural facts about a tree — each parent's child list and each
/// child's position in it — valid for the duration of one structural query such as a cascade or
/// a selector <c>Find</c>.
/// </summary>
/// <remarks>
/// <para><see cref="ITreeNode"/> exposes only <see cref="ITreeNode.Parent"/> and
/// <see cref="ITreeNode.Children"/>, so a sibling question (<c>:last-child</c>, <c>A + B</c>,
/// <c>:nth-child</c>) answered from scratch walks the parent's children: O(n) per node and O(n²)
/// per cascade over n siblings. Inside a scope the first question about a parent materialises its
/// child list and an index once; every later question about any of its children is O(1).</para>
///
/// <para>The tree MUST NOT change while a scope is in use: a cached child list is never re-read,
/// and a selector may keep its answers in the scope (<see cref="GetOrAdd"/>), which depend on the
/// nodes' classes, states and attributes as well as on the tree's shape. Scopes nest: an inner
/// <see cref="Begin"/> joins the outer scope, and the cache is dropped when the outermost scope is
/// disposed. <see cref="BeginIsolated"/> does not join: an operation that must see the tree as it
/// is now (a cascade) opens one, so a scope its caller holds across a change cannot give it
/// answers from before. A scope belongs to the thread that opened it (the cascade is
/// single-threaded per NFR-6).</para>
///
/// <para>Outside any scope the static helpers still answer correctly, by walking the parent's
/// children on every call.</para>
/// </remarks>
public sealed class TreeQueryScope : IDisposable
{
    [ThreadStatic]
    private static TreeQueryScope? t_current;

    // The last closed scope, kept for the thread's next query so its tables keep their capacity
    // instead of regrowing from empty on every cascade (most of a cascade's allocations otherwise).
    [ThreadStatic]
    private static TreeQueryScope? t_spare;

    // A spare keeps at most this many entries' worth of capacity per table, so one huge tree
    // does not pin its tables for the life of the thread.
    private const int RetainedCapacity = 8192;

    private readonly Dictionary<ITreeNode, SiblingTable> _byParent = new();
    private readonly Dictionary<(object Key, ITreeNode Node), object> _memo = new();
    private TreeQueryScope? _outer;
    private int _depth;

    private TreeQueryScope()
    {
    }

    /// <summary>The spare scope if there is one, else a new one; either has an empty cache.</summary>
    private static TreeQueryScope Rent(TreeQueryScope? outer)
    {
        var scope = t_spare ?? new TreeQueryScope();
        t_spare = null;
        scope._outer = outer;
        return scope;
    }

    /// <summary>The scope open on this thread, or <see langword="null"/> if none is.</summary>
    public static TreeQueryScope? Current => t_current;

    /// <summary>
    /// Open a scope on this thread (or join the one already open). Dispose the result when the
    /// query is done.
    /// </summary>
    /// <returns>The scope open on this thread; dispose it once per <see cref="Begin"/>.</returns>
    public static TreeQueryScope Begin()
    {
        var scope = t_current ??= Rent(outer: null);
        scope._depth++;
        return scope;
    }

    /// <summary>
    /// Open a scope with an empty cache, whether or not one is open on this thread. It is
    /// <see cref="Current"/> (and what <see cref="Begin"/> joins) until it is disposed; then the
    /// scope that was open before is current again, with its cache as it was.
    /// </summary>
    /// <returns>The new scope; dispose it before the scope that was open before.</returns>
    public static TreeQueryScope BeginIsolated()
    {
        var scope = Rent(outer: t_current);
        scope._depth = 1;
        return t_current = scope;
    }

    /// <summary>Leave the scope; the last dispose of a scope drops its cache.</summary>
    public void Dispose()
    {
        if (_depth == 0)
        {
            return;
        }

        _depth--;
        if (_depth == 0)
        {
            _byParent.Clear();
            _memo.Clear();
            _byParent.TrimExcess(Math.Min(_byParent.EnsureCapacity(0), RetainedCapacity));
            _memo.TrimExcess(Math.Min(_memo.EnsureCapacity(0), RetainedCapacity));
            if (ReferenceEquals(t_current, this))
            {
                // Skip an outer scope that was disposed early, while this one was open.
                var outer = _outer;
                while (outer is { _depth: 0 })
                {
                    outer = outer._outer;
                }

                t_current = outer;
                _outer = null;
                t_spare = this;
            }
        }
    }

    /// <summary>
    /// Find <paramref name="node"/> among its parent's children. Returns <see langword="false"/>
    /// for a root, or for a node its parent does not list.
    /// </summary>
    /// <param name="node">The node to locate.</param>
    /// <param name="siblings">The parent's children, in order (including <paramref name="node"/>).</param>
    /// <param name="index">The node's zero-based position in <paramref name="siblings"/>, or -1.</param>
    /// <returns><see langword="true"/> when the node was found among its parent's children.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="node"/> is <see langword="null"/>.</exception>
    public static bool TryLocate(ITreeNode node, out IReadOnlyList<ITreeNode> siblings, out int index)
    {
        ArgumentNullException.ThrowIfNull(node);
        var parent = node.Parent;
        if (parent is null)
        {
            siblings = Array.Empty<ITreeNode>();
            index = -1;
            return false;
        }

        var scope = t_current;
        if (scope is not null)
        {
            var table = scope.TableFor(parent);
            siblings = table.Children;
            return table.Index.TryGetValue(node, out index) || (index = -1) >= 0;
        }

        // No scope: one walk of the parent's children.
        var list = new List<ITreeNode>();
        index = -1;
        foreach (var child in parent.Children)
        {
            if (index < 0 && (ReferenceEquals(child, node) || node.Equals(child)))
            {
                index = list.Count;
            }

            list.Add(child);
        }

        siblings = list;
        return index >= 0;
    }

    /// <summary>
    /// Get a value cached in this scope under (<paramref name="key"/>, <paramref name="node"/>),
    /// computing it with <paramref name="factory"/> on first use. Selector languages use this to
    /// memoise per-parent facts (e.g. "nearest previous sibling matching this compound").
    /// </summary>
    /// <typeparam name="T">The cached value's type.</typeparam>
    /// <param name="key">An identity for the kind of fact (compared with <see cref="object.Equals(object?)"/>).</param>
    /// <param name="node">The node the fact is about.</param>
    /// <param name="factory">Computes the value on the first request in this scope.</param>
    /// <returns>The cached or newly computed value.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="InvalidCastException">A value cached under the same key and node is not a
    /// <typeparamref name="T"/>.</exception>
    public T GetOrAdd<T>(object key, ITreeNode node, Func<T> factory)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(factory);
        if (_memo.TryGetValue((key, node), out var existing))
        {
            return (T)existing;
        }

        var created = factory();
        _memo[(key, node)] = created;
        return created;
    }

    private SiblingTable TableFor(ITreeNode parent)
    {
        if (!_byParent.TryGetValue(parent, out var table))
        {
            table = new SiblingTable(parent.Children.ToArray());
            _byParent[parent] = table;
        }

        return table;
    }

    private sealed class SiblingTable
    {
        public SiblingTable(ITreeNode[] children)
        {
            Children = children;
            Index = new Dictionary<ITreeNode, int>(children.Length);
            for (var i = 0; i < children.Length; i++)
            {
                // First occurrence wins, matching the linear walk.
                Index.TryAdd(children[i], i);
            }
        }

        public ITreeNode[] Children { get; }

        public Dictionary<ITreeNode, int> Index { get; }
    }
}
