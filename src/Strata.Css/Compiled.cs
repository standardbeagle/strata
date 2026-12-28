namespace Strata.Css;

internal enum Combinator
{
    Descendant,
    Child,
    AdjacentSibling,
    GeneralSibling,
}

internal enum AttrOp
{
    Exists,
    Equals,
    StartsWith,
    EndsWith,
    Contains,

    /// <summary><c>~=</c>: one of the value's whitespace-separated words.</summary>
    Includes,

    /// <summary><c>|=</c>: the value, or the value followed by <c>-</c> at the start.</summary>
    DashMatch,
    GreaterThan,
    GreaterOrEqual,
    LessThan,
    LessOrEqual,
}

internal sealed class CompoundSelector
{
    /// <summary>
    /// The compound that stands for the <c>:has()</c> anchor at the left end of a relative
    /// selector: it matches exactly the element <c>:has()</c> is being tested against.
    /// </summary>
    public static readonly CompoundSelector Anchor = new()
    {
        IsAnchor = true,
        Classes = [],
        Attributes = [],
        Pseudos = [],
        TypedPredicates = [],
    };

    public bool IsAnchor { get; init; }

    public string? Kind { get; init; }
    public bool IsUniversal { get; init; }
    public string? Id { get; init; }
    public required string[] Classes { get; init; }
    public required AttributeMatcher[] Attributes { get; init; }
    public required PseudoEntry[] Pseudos { get; init; }
    public required TypedPredicate[] TypedPredicates { get; init; }

    /// <summary>The <see cref="TreeQueryScope"/> memo key for "this node or a descendant matches
    /// this compound" (<c>:has()</c>).</summary>
    public object SubtreeKey { get; } = new();
}

internal sealed class AttributeMatcher
{
    public required string Name { get; init; }
    public AttrOp Op { get; init; }
    public string? Value { get; init; }

    /// <summary>The <c>i</c> flag (<c>[a=b i]</c>): compare ASCII case-insensitively. <see cref="Value"/>
    /// is then stored ASCII-lowercased.</summary>
    public bool IgnoreCase { get; init; }

    /// <summary>The operand as a number: always set for the comparison ops, set for '=' when the
    /// operand was written as a bare number.</summary>
    public ExactNumber? Number { get; init; }

    /// <summary>
    /// For a numeric comparison, the same text as an <c>[expr]</c> predicate. When the node has
    /// no such attribute and <see cref="CssPredicates"/> is enabled, the comparison is evaluated
    /// against <see cref="ITreeNode.Underlying"/> instead, as it was before comparisons were
    /// native.
    /// </summary>
    public TypedPredicate? Fallback { get; init; }
}

internal abstract class PseudoEntry
{
    public abstract Specificity Specificity { get; }
}

internal sealed class SimplePseudo(string name, int position) : PseudoEntry
{
    public string Name { get; } = name;

    /// <summary>Offset of the ':' in the selector source, for diagnostics.</summary>
    public int Position { get; } = position;

    public override Specificity Specificity => new(0, 1, 0);
}

internal sealed class NotPseudo(ComplexSelector[] inner) : PseudoEntry
{
    public ComplexSelector[] Inner { get; } = inner;

    public override Specificity Specificity => MaxOf(Inner);

    internal static Specificity MaxOf(ComplexSelector[] selectors)
    {
        var max = Strata.Specificity.Zero;
        foreach (var s in selectors)
        {
            if (s.Specificity > max)
            {
                max = s.Specificity;
            }
        }

        return max;
    }
}

internal sealed class IsPseudo(ComplexSelector[] inner) : PseudoEntry
{
    public ComplexSelector[] Inner { get; } = inner;

    public override Specificity Specificity => NotPseudo.MaxOf(Inner);
}

internal sealed class WherePseudo(ComplexSelector[] inner) : PseudoEntry
{
    public ComplexSelector[] Inner { get; } = inner;

    public override Specificity Specificity => Strata.Specificity.Zero;
}

/// <summary>
/// <c>:has(&lt;relative-selector-list&gt;)</c>. Each item is stored as a complex selector whose
/// last (leftmost) part is <see cref="CompoundSelector.Anchor"/>, joined by the item's leading
/// combinator (descendant when none is written): <c>:has(&gt; a b)</c> is <c>ANCHOR &gt; a b</c>.
/// </summary>
internal sealed class HasPseudo(ComplexSelector[] inner) : PseudoEntry
{
    public ComplexSelector[] Inner { get; } = inner;

    public override Specificity Specificity => NotPseudo.MaxOf(Inner);
}

/// <summary>
/// <c>:nth-child(an+b)</c> and its kin: <see cref="FromEnd"/> counts from the last sibling
/// (<c>:nth-last-*</c>), <see cref="OfType"/> counts only siblings of the node's own
/// <see cref="ITreeNode.Kind"/> (<c>:nth-*-of-type</c>).
/// </summary>
internal sealed class NthPseudo(int a, int b, bool fromEnd, bool ofType) : PseudoEntry
{
    public int A { get; } = a;

    public int B { get; } = b;

    public bool FromEnd { get; } = fromEnd;

    public bool OfType { get; } = ofType;

    public override Specificity Specificity => new(0, 1, 0);
}

internal sealed class ComplexSelector
{
    private object[]? _levelKeys;

    public required CompoundSelector[] Parts { get; init; }
    public required Combinator[] Combinators { get; init; }
    public Specificity Specificity { get; init; }

    /// <summary>The <see cref="TreeQueryScope"/> memo key for "this node or an ancestor matches
    /// the selector from <c>Parts[level]</c> leftward". Stable per selector and level.</summary>
    public object LevelKey(int level)
    {
        var keys = _levelKeys;
        if (keys is null)
        {
            keys = new object[Parts.Length];
            for (var i = 0; i < keys.Length; i++)
            {
                keys[i] = new object();
            }

            keys = Interlocked.CompareExchange(ref _levelKeys, keys, null) ?? keys;
        }

        return keys[level];
    }
}
