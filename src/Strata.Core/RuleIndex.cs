namespace Strata.Core;

/// <summary>
/// A stylesheet's rules bucketed by one key of each selector's subject compound (tech-design
/// §2.1), so a node is tested only against rules that could match it.
/// </summary>
/// <remarks>
/// <para>A rule whose selector implements <see cref="ISummarizedSelector"/> is filed under its
/// subject's id if it has one, else its first class, else its type. Every other rule (no key, or no
/// summary) is universal. Each rule is in exactly one bucket, and each key is a necessary
/// condition for a match, so the candidates for a node — universal, plus the buckets for its id,
/// its classes and its kinds — are a superset of the rules that match it.</para>
///
/// <para>Ids and kinds are compared ordinally, as the CSS matcher compares them. Classes are
/// tested through the node's own set (<see cref="IReadOnlySet{T}.Contains"/>), as the matcher
/// does: an ordinal <see cref="HashSet{T}"/> is enumerated against the class buckets, any other
/// set is asked about each class key, so a set with a looser comparer still finds its rules.</para>
/// </remarks>
internal sealed class RuleIndex
{
    private static readonly int[] s_none = Array.Empty<int>();

    private readonly Dictionary<string, int[]> _byId;
    private readonly Dictionary<string, int[]> _byClass;
    private readonly Dictionary<string, int[]> _byKind;
    private readonly int[] _universal;
    private readonly ISelector[] _selectors;

    private RuleIndex(
        int version,
        IRule[] rules,
        Dictionary<string, int[]> byId,
        Dictionary<string, int[]> byClass,
        Dictionary<string, int[]> byKind,
        int[] universal,
        SelectorKeys[]?[] ancestors,
        PathTrie? paths)
    {
        Version = version;
        Rules = rules;
        _byId = byId;
        _byClass = byClass;
        _byKind = byKind;
        _universal = universal;
        _selectors = Array.ConvertAll(rules, r => r.Selector);
        Ancestors = ancestors;
        HasAncestorKeys = Array.Exists(ancestors, a => a is not null);
        Paths = paths;
    }

    /// <summary>True when some rule has <see cref="Ancestors"/> keys.</summary>
    public bool HasAncestorKeys { get; }

    /// <summary>Per rule, the keys its subject's ancestors must carry
    /// (<see cref="SelectorSummary.Ancestors"/>), or <see langword="null"/> for none.</summary>
    public SelectorKeys[]?[] Ancestors { get; }

    /// <summary>
    /// Every rule's dependency paths (<see cref="SelectorSummary.Paths"/>) merged into one trie,
    /// or <see langword="null"/> when some rule does not describe its paths.
    /// </summary>
    public PathTrie? Paths { get; }

    /// <summary>The stylesheet version the index was built from.</summary>
    public int Version { get; }

    /// <summary>The stylesheet's rules, in stylesheet order, as of <see cref="Version"/>.</summary>
    public IRule[] Rules { get; }

    public static RuleIndex Build(IStylesheet stylesheet)
    {
        var version = stylesheet.Version;
        var rules = stylesheet.Rules.ToArray();
        var byId = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        var byClass = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        var byKind = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        var universal = new List<int>();
        var ancestors = new SelectorKeys[]?[rules.Length];
        PathTrie? paths = new PathTrie();

        for (var i = 0; i < rules.Length; i++)
        {
            var summary = (rules[i].Selector as ISummarizedSelector)?.Summary;
            if (summary is { Ancestors.Count: > 0 })
            {
                ancestors[i] = summary.Ancestors.ToArray();
            }

            if (summary?.Paths is { } rulePaths)
            {
                paths?.AddAll(rulePaths);
            }
            else
            {
                paths = null;
            }

            if (summary?.Id is { } id)
            {
                Add(byId, id, i);
            }
            else if (summary is { Classes.Count: > 0 })
            {
                Add(byClass, summary.Classes[0], i);
            }
            else if (summary?.Kind is { } kind)
            {
                Add(byKind, kind, i);
            }
            else
            {
                universal.Add(i);
            }
        }

        return new RuleIndex(version, rules, Freeze(byId), Freeze(byClass), Freeze(byKind), universal.ToArray(), ancestors, paths);
    }

    /// <summary>
    /// The union of what the rules' selectors read besides the candidate node, as of now (a
    /// selector's reach may change after parsing, e.g. when a pseudo-class is re-registered).
    /// A rule without a summary is <see cref="SelectorReach.Unbounded"/>.
    /// </summary>
    public SelectorReach CurrentReach()
    {
        var reach = SelectorReach.None;
        foreach (var selector in _selectors)
        {
            reach |= selector is ISummarizedSelector summarized
                ? summarized.Summary.Reach
                : SelectorReach.Unbounded;
            if ((reach & SelectorReach.Unbounded) != 0)
            {
                break;
            }
        }

        return reach;
    }

    /// <summary>
    /// Fill <paramref name="into"/> with the indexes (into <see cref="Rules"/>) of every rule that
    /// could match <paramref name="node"/>, ascending and without duplicates.
    /// </summary>
    public void Candidates(ITreeNode node, List<int> into)
    {
        into.Clear();
        into.AddRange(_universal);
        var buckets = _universal.Length > 0 ? 1 : 0;

        if (_byId.Count > 0 && node.Id is { } id && _byId.TryGetValue(id, out var byId))
        {
            into.AddRange(byId);
            buckets++;
        }

        if (_byKind.Count > 0)
        {
            buckets += AddKind(node.Kind, into);
            if (node is IKindHierarchy hierarchy)
            {
                foreach (var kind in hierarchy.KindHierarchy)
                {
                    buckets += AddKind(kind, into);
                }
            }
        }

        if (_byClass.Count > 0)
        {
            var classes = node.Classes;
            if (classes.Count == 0)
            {
                // nothing to look up
            }
            else if (classes is HashSet<string> set && IsOrdinal(set.Comparer))
            {
                foreach (var cls in set)
                {
                    if (_byClass.TryGetValue(cls, out var bucket))
                    {
                        into.AddRange(bucket);
                        buckets++;
                    }
                }
            }
            else
            {
                foreach (var (cls, bucket) in _byClass)
                {
                    if (classes.Contains(cls))
                    {
                        into.AddRange(bucket);
                        buckets++;
                    }
                }
            }
        }

        if (buckets > 1)
        {
            // Merge to stylesheet order. A kind can repeat in a hierarchy (and equal Kind), so
            // drop duplicates too: a rule tested twice would be matched twice.
            into.Sort();
            var write = 1;
            for (var read = 1; read < into.Count; read++)
            {
                if (into[read] != into[write - 1])
                {
                    into[write++] = into[read];
                }
            }

            into.RemoveRange(write, into.Count - write);
        }
    }

    private int AddKind(string? kind, List<int> into)
    {
        if (kind is not null && _byKind.TryGetValue(kind, out var bucket))
        {
            into.AddRange(bucket);
            return 1;
        }

        return 0;
    }

    private static bool IsOrdinal(IEqualityComparer<string> comparer)
        => ReferenceEquals(comparer, EqualityComparer<string>.Default)
            || ReferenceEquals(comparer, StringComparer.Ordinal);

    private static void Add(Dictionary<string, List<int>> buckets, string key, int rule)
    {
        if (!buckets.TryGetValue(key, out var list))
        {
            list = new List<int>();
            buckets[key] = list;
        }

        list.Add(rule);
    }

    private static Dictionary<string, int[]> Freeze(Dictionary<string, List<int>> buckets)
    {
        var frozen = new Dictionary<string, int[]>(buckets.Count, StringComparer.Ordinal);
        foreach (var (key, list) in buckets)
        {
            frozen[key] = list.Count == 0 ? s_none : list.ToArray();
        }

        return frozen;
    }
}

/// <summary>
/// Dependency paths (<see cref="SelectorSummary.Paths"/>) of every rule, merged by source kind and
/// common prefix: following edges from a changed node's <see cref="Starts">start states</see>
/// reaches every node whose match may read it.
/// </summary>
internal sealed class PathTrie
{
    private readonly Dictionary<string, Node> _byKind = new(StringComparer.Ordinal);

    /// <summary>Paths whose source has no kind: they start at any changed node.</summary>
    private readonly Node _anyKind = new();

    public void AddAll(IReadOnlyList<SelectorPath> paths)
    {
        foreach (var path in paths)
        {
            Node cursor;
            if (path.Source.Kind is { } kind)
            {
                if (!_byKind.TryGetValue(kind, out cursor!))
                {
                    cursor = new Node();
                    _byKind[kind] = cursor;
                }
            }
            else
            {
                cursor = _anyKind;
            }

            foreach (var step in path.Steps)
            {
                cursor = cursor.Follow(step);
            }

            cursor.IsSubject = true;
        }
    }

    /// <summary>Every start state, whatever its source kind.</summary>
    public IEnumerable<Node> AllStarts => _byKind.Values.Prepend(_anyKind);

    /// <summary>The start states for a changed node: the paths whose source kind it has (its
    /// kind does not change, so it had that kind before the change too).</summary>
    public void Starts(ITreeNode node, List<Node> into)
    {
        into.Clear();
        if (_anyKind.Edges.Count > 0)
        {
            into.Add(_anyKind);
        }

        if (_byKind.Count == 0)
        {
            return;
        }

        AddKind(node.Kind, into);
        if (node is IKindHierarchy hierarchy)
        {
            foreach (var kind in hierarchy.KindHierarchy)
            {
                AddKind(kind, into);
            }
        }
    }

    private void AddKind(string? kind, List<Node> into)
    {
        if (kind is not null && _byKind.TryGetValue(kind, out var node) && !into.Contains(node))
        {
            into.Add(node);
        }
    }

    internal sealed class Node
    {
        private readonly Dictionary<SelectorStep, Edge> _byStep = new();

        /// <summary>The steps out of this state.</summary>
        public List<Edge> Edges { get; } = new();

        /// <summary>A path ends here: a node landed on in this state may match differently.</summary>
        public bool IsSubject { get; set; }

        public Node Follow(SelectorStep step)
        {
            if (!_byStep.TryGetValue(step, out var edge))
            {
                edge = new Edge(step.Combinator, step.Target, new Node());
                _byStep[step] = edge;
                Edges.Add(edge);
            }

            return edge.Next;
        }
    }

    internal sealed class Edge(SelectorCombinator combinator, SelectorKeys target, Node next)
    {
        public SelectorCombinator Combinator { get; } = combinator;

        public SelectorKeys Target { get; } = target;

        public Node Next { get; } = next;
    }
}
