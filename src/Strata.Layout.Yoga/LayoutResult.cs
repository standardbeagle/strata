namespace Strata.Layout.Yoga;

/// <summary>
/// The output of a <see cref="YogaLayoutPass"/>: per-node box rectangles in integer terminal
/// cells, plus a fast-path flag for trees that declared no layout-affecting properties.
/// </summary>
/// <remarks>
/// Rects are absolute within the laid-out root (offsets accumulate down the tree). A node that
/// was part of the input tree but not laid out (e.g. the root has no children) resolves to
/// <see cref="Rect.Empty"/> via <see cref="GetRect"/>. A result is immutable and may be read
/// from several threads.
/// </remarks>
public sealed class LayoutResult
{
    private readonly IReadOnlyDictionary<ITreeNode, Rect> _rects;
    private readonly IReadOnlySet<ITreeNode> _clipped;

    internal LayoutResult(
        IReadOnlyDictionary<ITreeNode, Rect> rects,
        IReadOnlySet<ITreeNode> clipped,
        bool trivial)
    {
        _rects = rects;
        _clipped = clipped;
        Trivial = trivial;
    }

    /// <summary>
    /// A result for a tree that declares no layout-affecting properties. Projections MAY skip
    /// honoring rects entirely and render in document order. See tech-design §4.2.
    /// </summary>
    public static LayoutResult TrivialResult { get; } = new(
        new Dictionary<ITreeNode, Rect>(),
        new HashSet<ITreeNode>(),
        trivial: true);

    /// <summary>
    /// <see langword="true"/> when no node declared <c>display</c>, padding, margin, sizing, gap,
    /// or a positional property, so the layout pass was skipped. Projections can render in
    /// document order. See tech-design §4.2.
    /// </summary>
    public bool Trivial { get; }

    /// <summary>The computed rectangle for <paramref name="node"/>.</summary>
    /// <param name="node">A node of the laid-out tree.</param>
    /// <returns>The node's absolute rect, or <see cref="Rect.Empty"/> if it was not laid out
    /// (always, for <see cref="TrivialResult"/>).</returns>
    /// <exception cref="ArgumentNullException"><paramref name="node"/> is <see langword="null"/>.</exception>
    public Rect GetRect(ITreeNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return _rects.TryGetValue(node, out var rect) ? rect : Rect.Empty;
    }

    /// <summary>Whether <paramref name="node"/>'s box overflowed its container and was clipped.</summary>
    /// <param name="node">A node of the laid-out tree.</param>
    /// <returns><see langword="true"/> if the layout pass clipped the node's box.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="node"/> is <see langword="null"/>.</exception>
    public bool IsClipped(ITreeNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return _clipped.Contains(node);
    }
}
