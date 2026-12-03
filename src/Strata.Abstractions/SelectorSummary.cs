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
    /// <param name="classes">Classes the node's <see cref="ITreeNode.Classes"/> must all contain.</param>
    /// <param name="reach">The other nodes whose state a match may read.</param>
    public SelectorSummary(string? kind, string? id, IReadOnlyList<string>? classes, SelectorReach reach)
    {
        Kind = kind;
        Id = id;
        Classes = classes ?? Array.Empty<string>();
        Reach = reach;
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

    /// <summary>Anything else, or unknown (<c>:has()</c>, a custom pseudo-class): any change
    /// anywhere may change the match.</summary>
    Unbounded = 1 << 30,
}
