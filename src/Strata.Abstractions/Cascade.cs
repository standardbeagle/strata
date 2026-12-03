using System.Diagnostics.CodeAnalysis;

namespace Strata;

/// <summary>
/// The cascade engine resolves a tree + stylesheet into a per-node computed value space
/// according to specificity, importance, and source-order rules.
/// </summary>
public interface ICascade
{
    /// <summary>Initial computation against a tree and stylesheet.</summary>
    /// <param name="root">The root of the tree to style.</param>
    /// <param name="stylesheet">The rules to apply.</param>
    /// <returns>An immutable result for every node under <paramref name="root"/>.</returns>
    ICascadeResult Compute(ITreeNode root, IStylesheet stylesheet);

    /// <summary>
    /// Incrementally update a prior result against a list of tree changes and, optionally,
    /// a new stylesheet. Implementations MUST avoid recomputing subtrees that cannot have
    /// been affected by any of the changes.
    /// </summary>
    /// <param name="prior">A result this engine computed for the same tree, before the changes.</param>
    /// <param name="treeChanges">The changes already applied to the tree since <paramref name="prior"/>.</param>
    /// <param name="newStylesheet">A replacement stylesheet, or <see langword="null"/> to keep the
    /// prior one.</param>
    /// <returns>A new result for the tree as it is now; <paramref name="prior"/> is not changed.</returns>
    ICascadeResult Update(
        ICascadeResult prior,
        IReadOnlyList<TreeChange> treeChanges,
        IStylesheet? newStylesheet = null);
}

/// <summary>
/// The immutable result of a cascade computation. Provides per-node access to matched rules,
/// computed values, and origin diagnostics.
/// </summary>
/// <remarks>A result may be read from several threads at once, as long as the tree keeps the
/// shape it was computed for.</remarks>
public interface ICascadeResult
{
    /// <summary>Stylesheet version this result was computed against.</summary>
    int StylesheetVersion { get; }

    /// <summary>
    /// Resolved value for a property on a specific node, walking inheritance and falling back
    /// to the descriptor's initial value when no rule declares it.
    /// </summary>
    /// <typeparam name="TValue">The value type the property's descriptor produces (e.g.
    /// <c>LengthValue</c>).</typeparam>
    /// <param name="node">A node of the tree this result was computed for.</param>
    /// <param name="property">The property name (a longhand; a shorthand gives its initial value).</param>
    /// <returns>The computed value, with CSS-wide keywords resolved.</returns>
    /// <exception cref="InvalidOperationException">The property is not registered and no rule
    /// declares it on the node.</exception>
    /// <exception cref="InvalidCastException">The value is not a <typeparamref name="TValue"/>.</exception>
    TValue GetComputed<TValue>(ITreeNode node, string property)
        where TValue : IPropertyValue;

    /// <summary>
    /// Non-throwing variant of <see cref="GetComputed{TValue}"/>. Returns <see langword="true"/>
    /// and the resolved value when <paramref name="property"/> is registered; returns
    /// <see langword="false"/> with <paramref name="value"/> defaulted when it is not. Lets a
    /// projection read optional layout properties (e.g. <c>position</c>, <c>z-index</c>) without
    /// requiring the host to have registered the layout descriptor set.
    /// </summary>
    /// <typeparam name="TValue">The value type the property's descriptor produces.</typeparam>
    /// <param name="node">A node of the tree this result was computed for.</param>
    /// <param name="property">The property name.</param>
    /// <param name="value">The computed value when the property is registered; otherwise the default.</param>
    /// <returns><see langword="true"/> when <paramref name="property"/> is registered.</returns>
    /// <exception cref="InvalidCastException">The value is not a <typeparamref name="TValue"/>.</exception>
    bool TryGetComputed<TValue>(ITreeNode node, string property, [MaybeNullWhen(false)] out TValue value)
        where TValue : IPropertyValue;

    /// <summary>
    /// All rules that matched <paramref name="node"/>, ordered by cascade precedence
    /// (winner first).
    /// </summary>
    /// <param name="node">A node of the tree this result was computed for.</param>
    /// <returns>The matched rules; empty for a node no rule matched or that the result does not cover.</returns>
    IReadOnlyList<RuleApplication> GetMatchedRules(ITreeNode node);

    /// <summary>
    /// For diagnostics: describe why a property has its current value on a given node.
    /// </summary>
    /// <param name="node">A node of the tree this result was computed for.</param>
    /// <param name="property">The property name.</param>
    /// <returns>Whether the value was declared on the node (and by which rule), inherited (and from
    /// which ancestor) or the initial value.</returns>
    PropertyOrigin GetOrigin(ITreeNode node, string property);
}

/// <summary>A rule that matched a specific node, together with its match context.</summary>
/// <param name="Rule">The matching rule.</param>
/// <param name="Context">The captures its selector produced for the node.</param>
public readonly record struct RuleApplication(IRule Rule, MatchContext Context);

/// <summary>How a property's current value was determined for a node.</summary>
/// <param name="Kind">Whether the value was declared, inherited, or fell back to initial.</param>
/// <param name="Rule">The winning rule when <paramref name="Kind"/> is <see cref="OriginKind.Declared"/>; otherwise <see langword="null"/>.</param>
/// <param name="InheritedFrom">The ancestor that provided the value when <paramref name="Kind"/> is <see cref="OriginKind.Inherited"/>; otherwise <see langword="null"/>.</param>
public readonly record struct PropertyOrigin(
    OriginKind Kind,
    IRule? Rule,
    ITreeNode? InheritedFrom);

/// <summary>How a property's value was produced.</summary>
public enum OriginKind
{
    /// <summary>Value was declared by a rule matching this node directly.</summary>
    Declared,

    /// <summary>Value was inherited from an ancestor.</summary>
    Inherited,

    /// <summary>Value fell back to the descriptor's initial value.</summary>
    Initial,
}
