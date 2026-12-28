namespace Strata;

/// <summary>
/// Optional capability an <see cref="ISelector"/> MAY implement to describe, without matching,
/// which nodes it can match and which other nodes a match can depend on. The cascade engine uses
/// the summary to bucket rules (so a node is tested only against rules that could match it) and to
/// bound what an incremental update must recompute.
/// </summary>
/// <remarks>
/// A selector that does not implement this interface (for example a JSONPath selector) is treated
/// as unkeyed and <see cref="SelectorReach.Unbounded"/>: it is tested against every node, and any
/// tree change re-cascades the whole tree. Implementing it is purely an optimisation; a summary
/// MUST never exclude a node the selector would match.
/// </remarks>
public interface ISummarizedSelector
{
    /// <summary>
    /// The selector's summary. MAY be computed on each access (a selector whose dependencies can
    /// change after parsing, such as one using a mutable pseudo-class registry, should do so).
    /// </summary>
    SelectorSummary Summary { get; }
}

/// <summary>
/// What a selector's subject (rightmost) compound requires of a matching node, and what other
/// nodes the match reads. Each key is a necessary condition: if the selector matches a node,
/// the node satisfies every non-null key.
/// </summary>
public sealed class SelectorSummary
{
    /// <summary>Create a summary.</summary>
    /// <param name="kind">A type name the node must have, either as <see cref="ITreeNode.Kind"/> or
    /// in its <see cref="IKindHierarchy.KindHierarchy"/> (ordinal), or <see langword="null"/>.</param>
    /// <param name="id">The <see cref="ITreeNode.Id"/> the node must have (ordinal), or <see langword="null"/>.</param>
    /// <param name="classes">Classes the node's <see cref="ITreeNode.Classes"/> must all contain, or
    /// <see langword="null"/> for none. The list is kept, not copied: do not change it afterwards.</param>
    /// <param name="reach">The other nodes whose state a match may read.</param>
    /// <param name="paths">Every way a match reads another node's state (see <see cref="Paths"/>),
    /// or <see langword="null"/> if not described.</param>
    /// <param name="ancestors">Keys each of which some proper ancestor of a matching node must
    /// satisfy (see <see cref="Ancestors"/>), or <see langword="null"/> for none.</param>
    public SelectorSummary(
        string? kind,
        string? id,
        IReadOnlyList<string>? classes,
        SelectorReach reach,
        IReadOnlyList<SelectorPath>? paths = null,
        IReadOnlyList<SelectorKeys>? ancestors = null)
    {
        Kind = kind;
        Id = id;
        Classes = classes ?? Array.Empty<string>();
        Reach = reach;
        Paths = paths;
        Ancestors = ancestors ?? Array.Empty<SelectorKeys>();
    }

    /// <summary>A summary that says nothing: matches anything, may read any node.</summary>
    public static SelectorSummary Unknown { get; } = new(null, null, null, SelectorReach.Unbounded);

    /// <summary>Required type name (primary kind or any kind-hierarchy entry), or <see langword="null"/>.</summary>
    public string? Kind { get; }

    /// <summary>Required id, or <see langword="null"/>.</summary>
    public string? Id { get; }

    /// <summary>Required classes; empty when none.</summary>
    public IReadOnlyList<string> Classes { get; }

    /// <summary>The other nodes whose state a match may read.</summary>
    public SelectorReach Reach { get; }

    /// <summary>
    /// How a match reads the state (kind, id, classes, attributes, pseudo-states) of nodes other
    /// than the subject, or <see langword="null"/> when not described. Each path starts at a node
    /// R the match may read (its <see cref="SelectorPath.Source"/> keys are what R must satisfy
    /// to be read that way) and steps to the subject: every node whose match can change when R's
    /// state changes is reachable from R by following one path, each step landing on a node that
    /// satisfies the step's <see cref="SelectorStep.Target"/>. A selector that reads only its
    /// subject has no paths. What <see cref="SelectorReach.SiblingPosition"/> and
    /// <see cref="SelectorReach.ChildPresence"/> read is not described here: a node whose position or
    /// child presence changes counts as a node whose state changed.
    /// </summary>
    /// <remarks>The cascade uses paths to bound an incremental update to the nodes a change can
    /// reach (for <c>A + B</c>, the next sibling only); without them it falls back to
    /// <see cref="Reach"/>.</remarks>
    public IReadOnlyList<SelectorPath>? Paths { get; }

    /// <summary>
    /// Keys each of which some proper ancestor of a matching node must satisfy (the compounds to
    /// the left of a descendant or child combinator). The cascade rejects a rule without matching
    /// when no ancestor of the node carries a required kind, id or class. Empty when none.
    /// </summary>
    public IReadOnlyList<SelectorKeys> Ancestors { get; }
}

/// <summary>
/// Which nodes, other than the candidate itself, a selector's match may depend on. The cascade
/// uses this to bound incremental updates; <see cref="None"/> means the match reads only the
/// candidate's own kind, id, classes, attributes and pseudo-states.
/// </summary>
[Flags]
public enum SelectorReach
{
    /// <summary>Only the candidate node's own state.</summary>
    None = 0,

    /// <summary>The candidate's ancestors (descendant and child combinators).</summary>
    Ancestors = 1,

    /// <summary>The candidate's earlier siblings (adjacent and general sibling combinators).</summary>
    PrecedingSiblings = 2,

    /// <summary>The candidate's position among its siblings, or among its siblings of its kind
    /// (<c>:nth-child</c>, <c>:nth-last-child</c>, <c>:first-child</c>, <c>:last-child</c>,
    /// <c>:only-child</c>, and the <c>-of-type</c> forms). A sibling's kind never changes, so an
    /// insertion or removal is the only change that can move it.</summary>
    SiblingPosition = 4,

    /// <summary>Whether the candidate has children (<c>:empty</c>), not their state.</summary>
    ChildPresence = 8,

    /// <summary>The state of the descendants of a node the selector reads (<c>:has()</c> whose
    /// argument starts with a descendant or child combinator, e.g. <c>Row:has(.error)</c>): a
    /// change to a node's state counts as a change to each of its ancestors for the compound that
    /// holds the <c>:has()</c>. What is below such a node is read, not described, so an insertion
    /// or removal anywhere recomputes the whole tree.</summary>
    Descendants = 16,

    /// <summary>The state of the later siblings, and of their descendants, of a node the selector
    /// reads (<c>:has(+ x)</c>, <c>:has(~ x)</c>): a change to a node's state counts as a change
    /// to the earlier siblings of the node and of each of its ancestors. An insertion or removal
    /// anywhere recomputes the whole tree.</summary>
    FollowingSiblings = 32,

    /// <summary>Anything else, or unknown (a custom pseudo-class, a <c>:has()</c> whose argument
    /// reads outside the anchor's descendants and later siblings): any change anywhere may change
    /// the match.</summary>
    Unbounded = 1 << 30,
}

/// <summary>A step of a <see cref="SelectorSummary.Paths">dependency path</see>: from the current
/// node, the nodes it can lead to.</summary>
public enum SelectorCombinator
{
    /// <summary>Any descendant (the read node is an ancestor of the next compound's node).</summary>
    Descendant,

    /// <summary>Any child.</summary>
    Child,

    /// <summary>The next sibling only (CSS <c>+</c>, read left to right).</summary>
    NextSibling,

    /// <summary>Any later sibling (CSS <c>~</c>, read left to right).</summary>
    SubsequentSibling,
}

/// <summary>
/// Necessary conditions a compound selector puts on the node it matches: a node that fails any
/// non-null key cannot match the compound.
/// </summary>
/// <remarks>Immutable once built (do not change the classes list passed in). Equality is by value,
/// with the classes compared in order.</remarks>
public sealed class SelectorKeys : IEquatable<SelectorKeys>
{
    /// <summary>Create keys.</summary>
    /// <param name="kind">A type name the node must have (primary kind or kind hierarchy, ordinal), or <see langword="null"/>.</param>
    /// <param name="id">The id the node must have (ordinal), or <see langword="null"/>.</param>
    /// <param name="classes">Classes the node must all have.</param>
    public SelectorKeys(string? kind, string? id, IReadOnlyList<string>? classes)
    {
        Kind = kind;
        Id = id;
        Classes = classes ?? Array.Empty<string>();
    }

    /// <summary>Keys that every node satisfies.</summary>
    public static SelectorKeys Any { get; } = new(null, null, null);

    /// <summary>Required type name, or <see langword="null"/>.</summary>
    public string? Kind { get; }

    /// <summary>Required id, or <see langword="null"/>.</summary>
    public string? Id { get; }

    /// <summary>Required classes; empty when none.</summary>
    public IReadOnlyList<string> Classes { get; }

    /// <summary>True when the keys constrain nothing.</summary>
    public bool IsAny => Kind is null && Id is null && Classes.Count == 0;

    /// <summary>Does <paramref name="node"/> satisfy every key? Classes are tested through the
    /// node's own set, as a selector matcher does.</summary>
    /// <param name="node">The node to test.</param>
    /// <returns><see langword="true"/> when the node satisfies every non-null key.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="node"/> is <see langword="null"/>.</exception>
    public bool AdmitsNode(ITreeNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        if (Kind is not null && !string.Equals(Kind, node.Kind, StringComparison.Ordinal))
        {
            if (node is not IKindHierarchy hierarchy)
            {
                return false;
            }

            var found = false;
            foreach (var kind in hierarchy.KindHierarchy)
            {
                if (string.Equals(Kind, kind, StringComparison.Ordinal))
                {
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                return false;
            }
        }

        if (Id is not null && !string.Equals(Id, node.Id, StringComparison.Ordinal))
        {
            return false;
        }

        if (Classes.Count > 0)
        {
            var classes = node.Classes;
            foreach (var cls in Classes)
            {
                if (!classes.Contains(cls))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <inheritdoc/>
    public bool Equals(SelectorKeys? other)
    {
        if (other is null)
        {
            return false;
        }

        if (ReferenceEquals(this, other))
        {
            return true;
        }

        if (!string.Equals(Kind, other.Kind, StringComparison.Ordinal)
            || !string.Equals(Id, other.Id, StringComparison.Ordinal)
            || Classes.Count != other.Classes.Count)
        {
            return false;
        }

        for (var i = 0; i < Classes.Count; i++)
        {
            if (!string.Equals(Classes[i], other.Classes[i], StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    /// <inheritdoc/>
    public override bool Equals(object? obj) => Equals(obj as SelectorKeys);

    /// <inheritdoc/>
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Kind, StringComparer.Ordinal);
        hash.Add(Id, StringComparer.Ordinal);
        foreach (var cls in Classes)
        {
            hash.Add(cls, StringComparer.Ordinal);
        }

        return hash.ToHashCode();
    }
}

/// <summary>One step of a dependency path: move by <see cref="Combinator"/> to a node that must
/// satisfy <see cref="Target"/>.</summary>
/// <param name="Combinator">How the step moves.</param>
/// <param name="Target">What the node it lands on must satisfy.</param>
public sealed record SelectorStep(SelectorCombinator Combinator, SelectorKeys Target);

/// <summary>
/// One way a selector's match reads another node: from a node satisfying <see cref="Source"/>,
/// the <see cref="Steps"/> lead to the subject.
/// </summary>
public sealed class SelectorPath
{
    /// <summary>Create a path.</summary>
    /// <param name="source">What the read node must satisfy: the cascade starts the path only at
    /// a node with its kind, id and classes (a class the change toggles counts as present).</param>
    /// <param name="steps">The steps from the read node to the subject; not empty.</param>
    /// <param name="sourceReadsBelow">Whether the source compound reads below or after the read
    /// node (see <see cref="SourceReadsBelow"/>).</param>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> or <paramref name="steps"/> is
    /// <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="steps"/> is empty.</exception>
    public SelectorPath(SelectorKeys source, IReadOnlyList<SelectorStep> steps, bool sourceReadsBelow = false)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(steps);
        if (steps.Count == 0)
        {
            throw new ArgumentException("A path has at least one step.", nameof(steps));
        }

        Source = source;
        Steps = steps;
        SourceReadsBelow = sourceReadsBelow;
    }

    /// <summary>
    /// Whether the source compound reads the state of the read node's descendants or later
    /// siblings (it holds a <c>:has()</c>, see <see cref="SelectorReach.Descendants"/>): a change
    /// below or after a node can change whether that node satisfies the compound, so the cascade
    /// follows this path from such a node too. Paths without it start only at the changed node.
    /// </summary>
    public bool SourceReadsBelow { get; }

    /// <summary>What the read node must satisfy.</summary>
    public SelectorKeys Source { get; }

    /// <summary>The steps from the read node to the subject.</summary>
    public IReadOnlyList<SelectorStep> Steps { get; }

    /// <inheritdoc/>
    public override string ToString()
        => Format(Source) + string.Concat(Steps.Select(s => s.Combinator switch
        {
            SelectorCombinator.Descendant => " ",
            SelectorCombinator.Child => " > ",
            SelectorCombinator.NextSibling => " + ",
            _ => " ~ ",
        } + Format(s.Target)));

    private static string Format(SelectorKeys keys)
        => (keys.Kind ?? (keys.Id is null && keys.Classes.Count == 0 ? "*" : string.Empty))
            + (keys.Id is null ? string.Empty : "#" + keys.Id)
            + string.Concat(keys.Classes.Select(c => "." + c));
}
