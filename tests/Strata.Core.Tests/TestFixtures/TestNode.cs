namespace Strata.Core.Tests.TestFixtures;

/// <summary>
/// Minimal in-memory tree node for unit tests. Identity = reference equality, which
/// satisfies the spec's "two instances representing the same logical node compare equal"
/// requirement trivially.
/// </summary>
internal sealed class TestNode : ITreeNode, IKindHierarchy
{
    private readonly Dictionary<string, object?> _attributes;
    private readonly List<TestNode> _children = new();

    public TestNode(string kind, string? id = null, IEnumerable<string>? classes = null, IEnumerable<string>? pseudoStates = null, IDictionary<string, object?>? attributes = null, IEnumerable<string>? kindHierarchy = null)
    {
        Kind = kind;
        Id = id;
        Classes = (classes ?? Enumerable.Empty<string>()).ToHashSet();
        PseudoStates = (pseudoStates ?? Enumerable.Empty<string>()).ToHashSet();
        // Default to a single-element chain (just the primary kind), so a TestNode with no
        // explicit hierarchy matches by Kind exactly as it did before this capability existed.
        KindHierarchy = (kindHierarchy ?? new[] { kind }).ToArray();
        _attributes = attributes is null
            ? new Dictionary<string, object?>(StringComparer.Ordinal)
            : new Dictionary<string, object?>(attributes, StringComparer.Ordinal);
    }

    public string Kind { get; }

    public IReadOnlyList<string> KindHierarchy { get; }

    public string? Id { get; }

    public IReadOnlySet<string> Classes { get; }

    public IReadOnlySet<string> PseudoStates { get; }

    public IReadOnlyList<TestNode> ChildNodes => _children;

    /// <summary>Read by <c>[expr]</c> predicates, through <see cref="Underlying"/>.</summary>
    public int ChildCount => _children.Count;

    public ITreeNode? Parent { get; private set; }

    public IEnumerable<ITreeNode> Children => _children;

    public object? Underlying => this;

    public TestNode Add(TestNode child)
    {
        child.Parent = this;
        _children.Add(child);
        return this;
    }

    public bool TryGetAttribute(string name, out object? value)
        => _attributes.TryGetValue(name, out value);

    // Mutators for incremental-cascade tests. Each returns the TreeChange it represents.

    public TreeChange Insert(int index, TestNode child)
    {
        child.Parent = this;
        _children.Insert(index, child);
        return new TreeChange.Inserted(child, index > 0 ? _children[index - 1] : null);
    }

    public TreeChange RemoveAt(int index)
    {
        var child = _children[index];
        _children.RemoveAt(index);
        child.Parent = null;
        return new TreeChange.Removed(child);
    }

    public TreeChange SetClass(string cls, bool on)
    {
        var set = (HashSet<string>)Classes;
        if (on)
        {
            set.Add(cls);
        }
        else
        {
            set.Remove(cls);
        }

        return new TreeChange.ClassChanged(this, cls, on);
    }

    public TreeChange SetPseudoState(string state, bool on)
    {
        var set = (HashSet<string>)PseudoStates;
        if (on)
        {
            set.Add(state);
        }
        else
        {
            set.Remove(state);
        }

        return new TreeChange.PseudoStateChanged(this, state, on);
    }

    public TreeChange SetAttribute(string name, object? value)
    {
        if (value is null)
        {
            _attributes.Remove(name);
        }
        else
        {
            _attributes[name] = value;
        }

        return new TreeChange.AttributeChanged(this, name);
    }
}
