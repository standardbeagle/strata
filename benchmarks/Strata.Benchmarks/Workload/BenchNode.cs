namespace Strata.Benchmarks;

/// <summary>
/// An in-memory tree node for the benchmarks and the cost tests that share their workload.
/// Identity is reference equality; classes and pseudo-states are ordinal hash sets, the way an
/// adapter would keep them. The mutators change the node and return the <see cref="TreeChange"/>
/// describing it, for <see cref="ICascade.Update"/>.
/// </summary>
public sealed class BenchNode : ITreeNode
{
    private readonly Dictionary<string, object?> _attributes = new(StringComparer.Ordinal);
    private readonly List<BenchNode> _children = new();
    private readonly HashSet<string> _classes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _pseudoStates = new(StringComparer.Ordinal);

    public BenchNode(string kind, string? id = null)
    {
        Kind = kind;
        Id = id;
    }

    public string Kind { get; }

    public string? Id { get; }

    public IReadOnlySet<string> Classes => _classes;

    public IReadOnlySet<string> PseudoStates => _pseudoStates;

    public ITreeNode? Parent { get; private set; }

    public IEnumerable<ITreeNode> Children => _children;

    public IReadOnlyList<BenchNode> ChildNodes => _children;

    public object? Underlying => this;

    /// <summary>The text a projection draws for this node (its <c>text</c> attribute).</summary>
    public string Text => _attributes.TryGetValue("text", out var text) ? text as string ?? string.Empty : string.Empty;

    public bool TryGetAttribute(string name, out object? value) => _attributes.TryGetValue(name, out value);

    public BenchNode Add(BenchNode child)
    {
        child.Parent = this;
        _children.Add(child);
        return child;
    }

    public BenchNode WithClass(string cls)
    {
        _classes.Add(cls);
        return this;
    }

    public BenchNode WithAttribute(string name, string value)
    {
        _attributes[name] = value;
        return this;
    }

    public BenchNode WithPseudoState(string state)
    {
        _pseudoStates.Add(state);
        return this;
    }

    public TreeChange SetClass(string cls, bool on)
    {
        if (on)
        {
            _classes.Add(cls);
        }
        else
        {
            _classes.Remove(cls);
        }

        return new TreeChange.ClassChanged(this, cls, on);
    }

    public TreeChange SetPseudoState(string state, bool on)
    {
        if (on)
        {
            _pseudoStates.Add(state);
        }
        else
        {
            _pseudoStates.Remove(state);
        }

        return new TreeChange.PseudoStateChanged(this, state, on);
    }

    public TreeChange SetAttribute(string name, string value)
    {
        _attributes[name] = value;
        return new TreeChange.AttributeChanged(this, name);
    }

    /// <summary>This node and every node under it, in document order.</summary>
    public IEnumerable<BenchNode> DescendantsAndSelf()
    {
        var pending = new Stack<BenchNode>();
        pending.Push(this);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            yield return node;
            for (var i = node._children.Count - 1; i >= 0; i--)
            {
                pending.Push(node._children[i]);
            }
        }
    }
}
