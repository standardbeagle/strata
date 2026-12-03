namespace Strata.Css;

/// <summary>
/// Registry of <em>simple</em> (non-functional) pseudo-class predicates. Functional forms
/// (<c>:nth-child(an+b)</c> and its <c>-last-</c>/<c>-of-type</c> forms, <c>:not(...)</c>, <c>:is(...)</c>, <c>:has(...)</c>) are
/// resolved at parse time and not handled here.
/// </summary>
public interface IPseudoClassRegistry
{
    /// <summary>Register a simple pseudo-class predicate.</summary>
    void Register(string name, Func<ITreeNode, bool> predicate);

    /// <summary>Evaluate a registered pseudo-class. Throws if the name is unknown.</summary>
    bool Test(string name, ITreeNode node);

    /// <summary>True if <paramref name="name"/> is registered.</summary>
    bool Contains(string name);
}

/// <summary>Default <see cref="IPseudoClassRegistry"/> seeded with the spec's built-ins.</summary>
public sealed class PseudoClassRegistry : IPseudoClassRegistry
{
    private readonly Dictionary<string, Func<ITreeNode, bool>> _predicates = new(StringComparer.Ordinal);

    // What each built-in reads besides the node's own state, for incremental cascade. A name
    // leaves this table when Register replaces it: a caller's predicate may read anything.
    private readonly Dictionary<string, SelectorReach> _builtInReach = new(StringComparer.Ordinal);

    /// <summary>Create a registry seeded with built-in pseudo-classes.</summary>
    public static PseudoClassRegistry CreateDefault()
    {
        var r = new PseudoClassRegistry();
        r.RegisterBuiltIn("focused", SelectorReach.None, n => n.PseudoStates.Contains("focused"));
        r.RegisterBuiltIn("selected", SelectorReach.None, n => n.PseudoStates.Contains("selected"));
        r.RegisterBuiltIn("hovered", SelectorReach.None, n => n.PseudoStates.Contains("hovered"));

        // The CSS spellings of the two interaction states, so a stylesheet written as CSS works.
        r.RegisterBuiltIn("hover", SelectorReach.None, n => n.PseudoStates.Contains("hovered"));
        r.RegisterBuiltIn("focus", SelectorReach.None, n => n.PseudoStates.Contains("focused"));
        r.RegisterBuiltIn("expanded", SelectorReach.None, n => n.PseudoStates.Contains("expanded"));
        r.RegisterBuiltIn("root", SelectorReach.None, n => n.Parent is null);
        r.RegisterBuiltIn("empty", SelectorReach.ChildPresence, n => !n.Children.Any());
        r.RegisterBuiltIn("first-child", SelectorReach.SiblingPosition, IsFirstChild);
        r.RegisterBuiltIn("last-child", SelectorReach.SiblingPosition, IsLastChild);
        r.RegisterBuiltIn("only-child", SelectorReach.SiblingPosition, n => IsFirstChild(n) && IsLastChild(n));

        // The -of-type forms count only siblings of the node's own Kind (Selectors 4 §13.4).
        r.RegisterBuiltIn("first-of-type", SelectorReach.SiblingPosition, IsFirstOfType);
        r.RegisterBuiltIn("last-of-type", SelectorReach.SiblingPosition, IsLastOfType);
        r.RegisterBuiltIn("only-of-type", SelectorReach.SiblingPosition, n => IsFirstOfType(n) && IsLastOfType(n));
        return r;
    }

    /// <inheritdoc/>
    public void Register(string name, Func<ITreeNode, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(predicate);
        _predicates[name] = predicate;
        _builtInReach.Remove(name);
    }

    private void RegisterBuiltIn(string name, SelectorReach reach, Func<ITreeNode, bool> predicate)
    {
        _predicates[name] = predicate;
        _builtInReach[name] = reach;
    }

    /// <summary>
    /// What the pseudo-class <paramref name="name"/> reads besides the node's own state: known
    /// for an unreplaced built-in, <see cref="SelectorReach.Unbounded"/> for anything registered
    /// by a caller.
    /// </summary>
    internal SelectorReach ReachOf(string name)
        => _builtInReach.TryGetValue(name, out var reach) ? reach : SelectorReach.Unbounded;

    /// <inheritdoc/>
    public bool Test(string name, ITreeNode node)
    {
        if (!_predicates.TryGetValue(name, out var predicate))
        {
            throw new InvalidOperationException(
                $"Unknown pseudo-class ':{name}'. Register it via PseudoClassRegistry.Register.");
        }

        return predicate(node);
    }

    /// <inheritdoc/>
    public bool Contains(string name) => _predicates.ContainsKey(name);

    // A node without a parent is first, last and only among its inclusive siblings
    // (Selectors 4 §13.3), as the document element is in a browser.
    private static bool IsFirstChild(ITreeNode node)
        => SelectorMatcher.TryPosition(node, out var index, out _) && index == 0;

    private static bool IsLastChild(ITreeNode node)
        => SelectorMatcher.TryPosition(node, out var index, out var count) && index == count - 1;

    private static bool IsFirstOfType(ITreeNode node)
        => SelectorMatcher.TryTypePosition(node, out var index, out _) && index == 0;

    private static bool IsLastOfType(ITreeNode node)
        => SelectorMatcher.TryTypePosition(node, out var index, out var count) && index == count - 1;
}
