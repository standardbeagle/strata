namespace Strata.Core;

/// <summary>
/// The kinds, ids and classes carried by a node's ancestors, counted, so a rule whose selector
/// needs an ancestor with a key no ancestor has is rejected without walking the ancestors
/// (Servo's and Blink's ancestor filter, exact rather than a Bloom filter).
/// </summary>
/// <remarks>
/// <para>The filter holds a chain of nodes, nearest last, each the parent of the next.
/// <see cref="Align"/> makes it the chain of a given node and its ancestors; a pre-order walk
/// <see cref="Enter"/>s a node before its children, so moving between neighbours costs O(1)
/// amortised and a jump elsewhere O(depth).</para>
///
/// <para>Kinds (with <see cref="IKindHierarchy"/> entries) and ids compare ordinally, as the CSS
/// matcher does. Classes are counted only from an ordinal <see cref="HashSet{T}"/>; while any
/// node in the chain has another kind of class set (whose comparer may be looser), class keys
/// never reject. The filter only ever says "may contain": a <c>false</c> answer is exact.</para>
/// </remarks>
internal sealed class AncestorFilter
{
    private readonly List<ITreeNode> _chain = new();
    private readonly Dictionary<string, int> _kinds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _ids = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _classes = new(StringComparer.Ordinal);
    private readonly List<ITreeNode> _scratch = new();
    private int _opaqueClassSets;

    /// <summary>Make the chain <paramref name="nearest"/> and its ancestors (empty for <see langword="null"/>).</summary>
    public void Align(ITreeNode? nearest)
    {
        while (_chain.Count > 0)
        {
            var top = _chain[^1];
            if (nearest is not null && (ReferenceEquals(top, nearest) || top.Equals(nearest)))
            {
                return;
            }

            Leave();
        }

        if (nearest is null)
        {
            return;
        }

        _scratch.Clear();
        for (var cursor = nearest; cursor is not null; cursor = cursor.Parent)
        {
            _scratch.Add(cursor);
        }

        for (var i = _scratch.Count - 1; i >= 0; i--)
        {
            Enter(_scratch[i]);
        }

        _scratch.Clear();
    }

    /// <summary>Add <paramref name="node"/>, a child of the current nearest node, as the nearest.</summary>
    public void Enter(ITreeNode node)
    {
        _chain.Add(node);
        Count(node, +1);
    }

    /// <summary>Could some node in the chain satisfy each of <paramref name="keys"/>' kind, id and
    /// classes? Each key is a necessary condition of one ancestor, so a <c>false</c> is exact.</summary>
    public bool MayContain(SelectorKeys[] keys)
    {
        foreach (var k in keys)
        {
            if (k.Kind is not null && !_kinds.ContainsKey(k.Kind))
            {
                return false;
            }

            if (k.Id is not null && !_ids.ContainsKey(k.Id))
            {
                return false;
            }

            if (_opaqueClassSets == 0)
            {
                foreach (var cls in k.Classes)
                {
                    if (!_classes.ContainsKey(cls))
                    {
                        return false;
                    }
                }
            }
        }

        return true;
    }

    private void Leave()
    {
        var node = _chain[^1];
        _chain.RemoveAt(_chain.Count - 1);
        Count(node, -1);
    }

    // The node's own keys are read on entering and on leaving: the tree's state does not change
    // during a cascade, so both see the same keys.
    private void Count(ITreeNode node, int delta)
    {
        Bump(_kinds, node.Kind, delta);
        if (node is IKindHierarchy hierarchy)
        {
            foreach (var kind in hierarchy.KindHierarchy)
            {
                Bump(_kinds, kind, delta);
            }
        }

        Bump(_ids, node.Id, delta);

        var classes = node.Classes;
        if (classes.Count == 0)
        {
            return;
        }

        if (classes is HashSet<string> set
            && (ReferenceEquals(set.Comparer, EqualityComparer<string>.Default)
                || ReferenceEquals(set.Comparer, StringComparer.Ordinal)))
        {
            foreach (var cls in set)
            {
                Bump(_classes, cls, delta);
            }
        }
        else
        {
            _opaqueClassSets += delta;
        }
    }

    private static void Bump(Dictionary<string, int> counts, string? key, int delta)
    {
        if (key is null)
        {
            return;
        }

        if (counts.TryGetValue(key, out var count))
        {
            count += delta;
            if (count == 0)
            {
                counts.Remove(key);
            }
            else
            {
                counts[key] = count;
            }
        }
        else if (delta > 0)
        {
            counts[key] = delta;
        }
    }
}
