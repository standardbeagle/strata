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
        int[] universal)
    {
        Version = version;
        Rules = rules;
        _byId = byId;
        _byClass = byClass;
        _byKind = byKind;
        _universal = universal;
        _selectors = Array.ConvertAll(rules, r => r.Selector);
    }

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

        for (var i = 0; i < rules.Length; i++)
        {
            var summary = (rules[i].Selector as ISummarizedSelector)?.Summary;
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

        return new RuleIndex(version, rules, Freeze(byId), Freeze(byClass), Freeze(byKind), universal.ToArray());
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
