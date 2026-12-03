namespace Strata.Core;

/// <summary>A concrete <see cref="IRule"/> pairing a selector with declarations.</summary>
/// <remarks>Immutable as long as the declarations list passed in is not changed afterwards (it is
/// kept, not copied).</remarks>
public sealed class Rule : IRule
{
    /// <summary>Create a rule.</summary>
    /// <param name="selector">Which nodes the rule applies to.</param>
    /// <param name="declarations">The declarations, in source order (a later one for the same
    /// property wins within the rule).</param>
    /// <param name="sourceOrder">The rule's position among the stylesheet's rules; the later rule
    /// wins a tie in specificity and importance.</param>
    /// <exception cref="ArgumentNullException"><paramref name="selector"/> or
    /// <paramref name="declarations"/> is <see langword="null"/>.</exception>
    public Rule(ISelector selector, IReadOnlyList<Declaration> declarations, int sourceOrder)
    {
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentNullException.ThrowIfNull(declarations);
        Selector = selector;
        Declarations = declarations;
        SourceOrder = sourceOrder;
    }

    /// <inheritdoc/>
    public ISelector Selector { get; }

    /// <inheritdoc/>
    public IReadOnlyList<Declaration> Declarations { get; }

    /// <inheritdoc/>
    public int SourceOrder { get; }
}
