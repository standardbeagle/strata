using Facebook.Yoga;
using Strata.Core.Properties;
using Strata.Properties.Styling;
using YogaNode = Facebook.Yoga.Node;

namespace Strata.Layout.Yoga;

/// <summary>
/// Builds a parallel Yoga tree from a styled Strata tree and computes per-node box rectangles
/// in integer terminal cells. The mapping from computed style to Yoga node properties follows
/// tech-design §4.1.
/// </summary>
/// <remarks>
/// <para><b>Cell rounding.</b> Yoga computes in <see cref="float"/>; the terminal addresses
/// integer cells only. Yoga's own pixel-grid rounding is switched off (point scale factor 0)
/// because it rounds each offset relative to its parent, and summing rounded offsets down the tree
/// drifts: a child could land a cell outside its parent. Instead each absolute edge is rounded to
/// the nearest cell (half up, as Yoga and browsers do), and widths/heights are derived as
/// <c>round(right) - round(left)</c>, so adjacent boxes share an exact boundary at every depth and
/// a child never leaves its parent's cells (the second documented Phase 4 risk).</para>
///
/// <para><b>Yoga copy-on-write.</b> <see cref="LayoutAlgorithm.CalculateLayout"/> may clone child
/// nodes internally, so the <see cref="YogaNode"/> references captured at build time are not the
/// ones that carry results. Rects are therefore recovered by index-walking from the root with
/// <see cref="YogaNode.GetChild"/>, zipped against the Strata children in the same build order.</para>
///
/// <para><b>Grid via flex emulation.</b> Yoga.Net 3.2.3 exposes the CSS-Grid API surface
/// (<c>Display.Grid</c>, grid templates, grid lines) but its layout algorithm does not honor it —
/// grid children collapse to the container origin. Per the Phase 4 risk note in docs/04-plan.md
/// ("fall back to flex-only for v1.0 and document grid as v1.1"), <c>display: grid</c> is
/// emulated with a wrapping flex row: each direct child is given an explicit width from the
/// <c>grid-template-columns</c> track at its column index and a height from the
/// <c>grid-template-rows</c> track at its row index, with <c>flex-shrink: 0</c> so the column
/// widths hold; Yoga's flex-wrap then flows the cells into rows, and a full-width row break
/// after each row's last column starts the next row however wide the container is. This produces a real
/// multi-column terminal grid. Native grid placement (spanning, named lines) is deferred to
/// v1.1 once the port's grid algorithm lands.</para>
///
/// <para><b>Text.</b> Given a text selector (the same function a projection draws node text
/// with), every leaf the selector returns text for gets a Yoga measure function, so an
/// <c>auto</c>-sized text leaf is as wide as its widest line in terminal cells
/// (<see cref="CellText"/>: wide characters and emoji 2, combining marks 0) and as tall as its
/// line count. When its width is constrained (a stretched column child, a shrunk flex item,
/// <c>max-width</c>) and the inherited <c>wrap</c> property is <c>wrap</c> (the initial value),
/// the text wraps at whitespace to the cells available and the height counts the wrapped lines;
/// <c>wrap: nowrap</c> keeps one line per <c>\n</c>. A declared <c>width</c>/<c>height</c> still
/// wins over the measurement, as in CSS. Without a selector no node is measured.</para>
/// </remarks>
public sealed class YogaLayoutPass
{
    // Shared by every node: no pixel-grid rounding (see class remarks). Read-only after creation.
    private static readonly Config UnroundedConfig = CreateConfig();

    private static Config CreateConfig()
    {
        var config = new Config();
        config.SetPointScaleFactor(0);
        return config;
    }

    /// <summary>
    /// Compute layout for the tree rooted at <paramref name="root"/> using <paramref name="cascade"/>'s
    /// computed values and <paramref name="available"/> as the root's available cell area.
    /// </summary>
    /// <returns>
    /// A <see cref="LayoutResult"/> with absolute integer-cell rects, or
    /// <see cref="LayoutResult.TrivialResult"/> when no node declares a layout-affecting property.
    /// </returns>
    public static LayoutResult Compute(ITreeNode root, ICascadeResult cascade, Size available)
        => Compute(root, cascade, available, textSelector: null);

    /// <summary>
    /// Compute layout as <see cref="Compute(ITreeNode, ICascadeResult, Size)"/> does, sizing each
    /// leaf by the text <paramref name="textSelector"/> returns for it (see class remarks).
    /// </summary>
    /// <param name="root">The tree's root.</param>
    /// <param name="cascade">The computed style for the tree.</param>
    /// <param name="available">The root's available cell area.</param>
    /// <param name="textSelector">
    /// The text each leaf displays, or <see langword="null"/> for a leaf with none (it is not
    /// measured). Pass the projection's own <c>TextSelector</c> so the boxes fit what it draws.
    /// <see langword="null"/> measures no node.
    /// </param>
    public static LayoutResult Compute(
        ITreeNode root, ICascadeResult cascade, Size available, Func<ITreeNode, string?>? textSelector)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(cascade);

        if (!AnyNodeAffectsLayout(root, cascade))
        {
            return LayoutResult.TrivialResult;
        }

        var availWidth = available.IsWidthBounded ? available.Width : float.NaN;
        var availHeight = available.IsHeightBounded ? available.Height : float.NaN;

        // Build the parallel Yoga tree in the same child order as the Strata tree, so rects can
        // be recovered later by index-walking from the root (see class remarks on copy-on-write).
        // A grid with fr tracks needs its container's size first: lay out once, resolve the fr
        // tracks to cells from the container's content box, and lay out again. Each pass settles
        // one more level of nested fr grids.
        Dictionary<ITreeNode, ResolvedTracks>? resolved = null;
        var text = textSelector is null ? null : new LeafText(textSelector);
        YogaNode yogaRoot;
        for (var pass = 0; ; pass++)
        {
            var hasFrGrid = false;
            yogaRoot = BuildNode(root, cascade, resolved, text, ref hasFrGrid);
            LayoutAlgorithm.CalculateLayout(yogaRoot, availWidth, availHeight, Direction.LTR);
            if (!hasFrGrid || pass == MaxFrPasses)
            {
                break;
            }

            var next = new Dictionary<ITreeNode, ResolvedTracks>();
            ResolveFrTracks(root, yogaRoot, cascade, next);
            if (resolved is not null && SameTracks(resolved, next))
            {
                break;
            }

            resolved = next;
        }

        var rects = new Dictionary<ITreeNode, Rect>();
        var clipped = new HashSet<ITreeNode>();
        Recover(root, yogaRoot, originX: 0d, originY: 0d, rects, clipped, cascade);

        return new LayoutResult(rects, clipped, trivial: false);
    }

    private const int MaxFrPasses = 8;

    /// <summary>A grid container's track sizes in cells, fr tracks resolved (null: not resolved).</summary>
    private sealed record ResolvedTracks(double[]? Columns, double[]? Rows);

    private static YogaNode BuildNode(
        ITreeNode node,
        ICascadeResult cascade,
        Dictionary<ITreeNode, ResolvedTracks>? resolved,
        LeafText? text,
        ref bool hasFrGrid)
    {
        var yoga = new YogaNode(UnroundedConfig);
        ApplyStyle(yoga, node, cascade);

        if (text is not null && !node.Children.Any() && text.For(node) is { } content)
        {
            var wrap = !cascade.TryGetComputed<EnumValue>(node, StylingProperties.Wrap, out var w)
                || w.Value != "nowrap";
            yoga.SetMeasureFunc((_, width, widthMode, _, _) => MeasureText(content, wrap, width, widthMode));
        }

        var isGrid = Enum(node, cascade, LayoutProperties.Display) == "grid";
        var columns = isGrid ? TrackList(node, cascade, LayoutProperties.GridTemplateColumns) : default;
        var rows = isGrid ? TrackList(node, cascade, LayoutProperties.GridTemplateRows) : default;
        ResolvedTracks? tracks = null;
        if (isGrid && (HasFr(columns) || HasFr(rows)))
        {
            hasFrGrid = true;
            resolved?.TryGetValue(node, out tracks);
        }

        var index = 0;
        var yogaIndex = 0;
        var children = node.Children.ToList();
        var columnCount = isGrid ? GridColumnCount(columns) : 0;
        foreach (var child in children)
        {
            var childYoga = BuildNode(child, cascade, resolved, text, ref hasFrGrid);
            if (isGrid)
            {
                ApplyGridCell(childYoga.Style, index, columns, rows, tracks);
            }

            yoga.InsertChild(childYoga, (UIntPtr)yogaIndex++);
            index++;

            // The end of a grid row: a full-width line break, so the next cell starts a row
            // whatever width the container has left (see GridRowBreak).
            if (isGrid && index % columnCount == 0 && index < children.Count)
            {
                yoga.InsertChild(GridRowBreak(node, cascade), (UIntPtr)yogaIndex++);
            }
        }

        return yoga;
    }

    /// <summary>
    /// A text leaf's Yoga measurement: its widest line in cells and its line count, wrapped to
    /// the whole cells available when Yoga constrains the width and the leaf wraps. An exact
    /// width is Yoga's to keep (it uses the available width, not this one); an at-most width can
    /// be exceeded by <c>nowrap</c> text or a single wide character, which then overflows.
    /// </summary>
    private static YGSize MeasureText(string text, bool wrap, float width, MeasureMode widthMode)
    {
        int? wrapWidth = wrap && widthMode != MeasureMode.Undefined && float.IsFinite(width)
            ? (int)Math.Max(0, Math.Floor(width + 1e-4))
            : null;
        var (cells, lines) = CellText.Measure(text, wrapWidth);
        return new YGSize { Width = cells, Height = lines };
    }

    /// <summary>Each leaf's text, read from the selector once per <see cref="Compute(ITreeNode, ICascadeResult, Size, Func{ITreeNode, string?}?)"/>.</summary>
    private sealed class LeafText(Func<ITreeNode, string?> selector)
    {
        private readonly Dictionary<ITreeNode, string?> _cache = new();

        public string? For(ITreeNode node)
        {
            if (!_cache.TryGetValue(node, out var value))
            {
                value = selector(node);
                _cache[node] = value;
            }

            return value;
        }
    }

    /// <summary>The number of columns a grid's <c>grid-template-columns</c> declares (1 for none).</summary>
    private static int GridColumnCount(TrackListValue columns)
        => columns.Tracks.IsDefaultOrEmpty ? 1 : columns.Tracks.Length;

    /// <summary>
    /// The Yoga child index of a node's <paramref name="childIndex"/>-th child: in a grid, a row
    /// break follows every full row (see <see cref="GridRowBreak"/>).
    /// </summary>
    private static int YogaChildIndex(ITreeNode node, ICascadeResult cascade, int childIndex)
        => Enum(node, cascade, LayoutProperties.Display) == "grid"
            ? childIndex + (childIndex / GridColumnCount(TrackList(node, cascade, LayoutProperties.GridTemplateColumns)))
            : childIndex;

    /// <summary>
    /// A grid row break: an empty node as wide as the container, which the wrapping flex row puts
    /// on a line of its own, so a row ends after its last column even when the container is wider
    /// than the tracks. It is as tall as the row gap, which the grid draws this way instead of as a
    /// Yoga row gap (that would count twice, around the break's line).
    /// </summary>
    private static YogaNode GridRowBreak(ITreeNode node, ICascadeResult cascade)
    {
        var spacer = new YogaNode(UnroundedConfig);
        spacer.Style.FlexShrink = FloatOptional.Zero;
        spacer.Style.SetDimension(Dimension.Width, StyleSizeLength.Percent(100));
        var gap = Length(node, cascade, LayoutProperties.RowGap);
        if (gap.Unit == LengthUnit.Auto)
        {
            gap = Length(node, cascade, LayoutProperties.Gap);
        }

        spacer.Style.SetDimension(Dimension.Height, gap.Unit is LengthUnit.Cells or LengthUnit.Percent
            ? ToSizeLength(gap)
            : StyleSizeLength.Points(0));
        return spacer;
    }

    private static bool HasFr(TrackListValue tracks)
        => !tracks.Tracks.IsDefaultOrEmpty && tracks.Tracks.Any(t => t.Unit == LengthUnit.Fr);

    /// <summary>
    /// Resolve every fr grid's tracks against its content box from the previous pass (CSS Grid
    /// §12.7: the free space left after fixed and percentage tracks and gaps, shared in proportion
    /// to the fr factors, with a divisor of at least 1).
    /// </summary>
    private static void ResolveFrTracks(
        ITreeNode node,
        YogaNode yoga,
        ICascadeResult cascade,
        Dictionary<ITreeNode, ResolvedTracks> resolved)
    {
        if (Enum(node, cascade, LayoutProperties.Display) == "grid")
        {
            var columns = TrackList(node, cascade, LayoutProperties.GridTemplateColumns);
            var rows = TrackList(node, cascade, LayoutProperties.GridTemplateRows);
            if (HasFr(columns) || HasFr(rows))
            {
                var layout = yoga.Layout;
                var innerWidth = Finite(layout.Dimension(Dimension.Width))
                    - layout.Padding(PhysicalEdge.Left) - layout.Padding(PhysicalEdge.Right)
                    - layout.Border(PhysicalEdge.Left) - layout.Border(PhysicalEdge.Right);
                var innerHeight = Finite(layout.Dimension(Dimension.Height))
                    - layout.Padding(PhysicalEdge.Top) - layout.Padding(PhysicalEdge.Bottom)
                    - layout.Border(PhysicalEdge.Top) - layout.Border(PhysicalEdge.Bottom);
                var columnGap = GridGap(node, cascade, LayoutProperties.ColumnGap, innerWidth);
                var rowGap = GridGap(node, cascade, LayoutProperties.RowGap, innerHeight);
                resolved[node] = new ResolvedTracks(
                    HasFr(columns) ? ResolveAxis(columns, innerWidth, columnGap) : null,
                    HasFr(rows) ? ResolveAxis(rows, innerHeight, rowGap) : null);
            }
        }

        var i = 0;
        foreach (var child in node.Children)
        {
            var childYoga = yoga.GetChild((UIntPtr)YogaChildIndex(node, cascade, i))
                ?? throw new InvalidOperationException(
                    $"Yoga child at index {i} was missing after layout; tree build is out of sync.");
            ResolveFrTracks(child, childYoga, cascade, resolved);
            i++;
        }
    }

    private static double GridGap(ITreeNode node, ICascadeResult cascade, string axisProperty, double inner)
    {
        var gap = Length(node, cascade, axisProperty);
        if (gap.Unit == LengthUnit.Auto)
        {
            gap = Length(node, cascade, LayoutProperties.Gap);
        }

        return gap.Unit switch
        {
            LengthUnit.Cells => gap.Value,
            LengthUnit.Percent => inner * gap.Value / 100,
            _ => 0,
        };
    }

    private static double[] ResolveAxis(TrackListValue tracks, double inner, double gap)
    {
        var list = tracks.Tracks;
        var sizes = new double[list.Length];
        var used = gap * (list.Length - 1);
        var frSum = 0d;
        for (var i = 0; i < list.Length; i++)
        {
            var t = list[i];
            switch (t.Unit)
            {
                case LengthUnit.Cells:
                    used += t.Value;
                    break;
                case LengthUnit.Percent:
                    used += inner * t.Value / 100;
                    break;
                case LengthUnit.Fr:
                    frSum += t.Value;
                    break;
            }
        }

        var free = Math.Max(0, inner - used);
        for (var i = 0; i < list.Length; i++)
        {
            // A hair under the exact share, so float noise never pushes a row past the container
            // width and wraps it early; cell rounding absorbs the difference.
            sizes[i] = list[i].Unit == LengthUnit.Fr && frSum > 0
                ? Math.Max(0, (free * list[i].Value / Math.Max(1, frSum)) - 1e-3)
                : double.NaN;
        }

        return sizes;
    }

    private static bool SameTracks(Dictionary<ITreeNode, ResolvedTracks> a, Dictionary<ITreeNode, ResolvedTracks> b)
    {
        if (a.Count != b.Count)
        {
            return false;
        }

        foreach (var (node, ta) in a)
        {
            if (!b.TryGetValue(node, out var tb) || !Same(ta.Columns, tb.Columns) || !Same(ta.Rows, tb.Rows))
            {
                return false;
            }
        }

        return true;

        static bool Same(double[]? x, double[]? y)
            => x is null ? y is null : y is not null && x.AsSpan().SequenceEqual(y);
    }

    /// <summary>
    /// Size a grid cell's Yoga node from its parent track lists (grid-as-flex emulation).
    /// Column index = <paramref name="childIndex"/> mod column-count; row index = childIndex /
    /// column-count, clamped to the last declared row track. Cells whose track is <c>auto</c> or
    /// missing are left flexible; fr tracks take their size from <paramref name="resolved"/> once
    /// a first pass has measured the container.
    /// </summary>
    private static void ApplyGridCell(
        Style style, int childIndex, TrackListValue columns, TrackListValue rows, ResolvedTracks? resolved)
    {
        var columnCount = columns.Tracks.IsDefaultOrEmpty ? 1 : columns.Tracks.Length;

        if (!columns.Tracks.IsDefaultOrEmpty)
        {
            var col = childIndex % columnCount;
            ApplyTrack(style, Dimension.Width, columns.Tracks[col], resolved?.Columns, col);
            style.FlexShrink = FloatOptional.Zero;
            style.FlexGrow = FloatOptional.Zero;
        }

        if (!rows.Tracks.IsDefaultOrEmpty)
        {
            var rowIndex = Math.Min(childIndex / columnCount, rows.Tracks.Length - 1);
            ApplyTrack(style, Dimension.Height, rows.Tracks[rowIndex], resolved?.Rows, rowIndex);
        }
    }

    private static void ApplyTrack(Style style, Dimension axis, LengthValue track, double[]? resolved, int index)
    {
        if (track.Unit == LengthUnit.Fr)
        {
            if (resolved is not null && !double.IsNaN(resolved[index]))
            {
                style.SetDimension(axis, StyleSizeLength.Points((float)resolved[index]));
            }

            return;
        }

        ApplyDimension(style, axis, track);
    }

    private static void Recover(
        ITreeNode node,
        YogaNode yoga,
        double originX,
        double originY,
        Dictionary<ITreeNode, Rect> rects,
        HashSet<ITreeNode> clipped,
        ICascadeResult cascade)
    {
        var layout = yoga.Layout;

        // Absolute float edges, each rounded on its own: adjacent and nested boxes share exact
        // integer boundaries because they share the float edge before rounding.
        var x = originX + Finite(layout.Position(PhysicalEdge.Left));
        var y = originY + Finite(layout.Position(PhysicalEdge.Top));
        var left = ToCell(x);
        var top = ToCell(y);
        var right = ToCell(x + Finite(layout.Dimension(Dimension.Width)));
        var bottom = ToCell(y + Finite(layout.Dimension(Dimension.Height)));

        var rect = new Rect(left, top, right - left, bottom - top);
        rects[node] = rect;

        if (layout.HadOverflow())
        {
            clipped.Add(node);
        }

        var i = 0;
        foreach (var child in node.Children)
        {
            var childYoga = yoga.GetChild((UIntPtr)YogaChildIndex(node, cascade, i))
                ?? throw new InvalidOperationException(
                    $"Yoga child at index {i} was missing after layout; tree build is out of sync.");
            Recover(child, childYoga, x, y, rects, clipped, cascade);
            i++;
        }
    }

    private static void ApplyStyle(YogaNode yoga, ITreeNode node, ICascadeResult cascade)
    {
        var style = yoga.Style;

        // display. Grid is emulated as a wrapping flex row (see class remarks): the native Yoga
        // grid algorithm is non-functional in this port.
        var display = Enum(node, cascade, LayoutProperties.Display);
        style.Display = display == "none" ? Display.None : Display.Flex;

        if (display == "grid")
        {
            style.FlexDirection = FlexDirection.Row;
            style.FlexWrap = Wrap.Wrap;
            style.AlignContent = Align.FlexStart;
        }
        else if (display == "block")
        {
            style.FlexDirection = FlexDirection.Column;
        }
        else if (display == "flex")
        {
            style.FlexDirection = Enum(node, cascade, LayoutProperties.FlexDirection) switch
            {
                "row" => FlexDirection.Row,
                "row-reverse" => FlexDirection.RowReverse,
                "column" => FlexDirection.Column,
                "column-reverse" => FlexDirection.ColumnReverse,
                _ => FlexDirection.Row,
            };

            // flex-wrap applies to flex containers only. Yoga's align-content defaults to
            // flex-start, CSS's (normal) stretches the lines over the free cross space.
            var wrap = Enum(node, cascade, LayoutProperties.FlexWrap);
            if (wrap != "nowrap")
            {
                style.FlexWrap = wrap == "wrap-reverse" ? Wrap.WrapReverse : Wrap.Wrap;
                style.AlignContent = Align.Stretch;
            }
        }

        style.AlignItems = Enum(node, cascade, LayoutProperties.AlignItems) switch
        {
            "flex-start" => Align.FlexStart,
            "center" => Align.Center,
            "flex-end" => Align.FlexEnd,
            "baseline" => Align.Baseline,
            _ => Align.Stretch,
        };

        style.JustifyContent = Enum(node, cascade, LayoutProperties.JustifyContent) switch
        {
            "center" => Justify.Center,
            "flex-end" => Justify.FlexEnd,
            "space-between" => Justify.SpaceBetween,
            "space-around" => Justify.SpaceAround,
            "space-evenly" => Justify.SpaceEvenly,
            _ => Justify.FlexStart,
        };

        // flex item sizing
        style.FlexGrow = new FloatOptional((float)Number(node, cascade, LayoutProperties.FlexGrow));
        style.FlexShrink = new FloatOptional((float)Number(node, cascade, LayoutProperties.FlexShrink));

        var basis = Length(node, cascade, LayoutProperties.FlexBasis);
        if (basis.Unit != LengthUnit.Auto)
        {
            style.FlexBasis = ToSizeLength(basis);
        }

        ApplyDimension(style, Dimension.Width, Length(node, cascade, LayoutProperties.Width));
        ApplyDimension(style, Dimension.Height, Length(node, cascade, LayoutProperties.Height));
        ApplyMinDimension(style, Dimension.Width, Length(node, cascade, LayoutProperties.MinWidth));
        ApplyMinDimension(style, Dimension.Height, Length(node, cascade, LayoutProperties.MinHeight));
        ApplyMaxDimension(style, Dimension.Width, Length(node, cascade, LayoutProperties.MaxWidth));
        ApplyMaxDimension(style, Dimension.Height, Length(node, cascade, LayoutProperties.MaxHeight));

        // box spacing, per side
        for (var side = 0; side < BoxSides.Length; side++)
        {
            ApplyEdge(style, BoxSides[side], Length(node, cascade, PaddingSides[side]), padding: true);
            ApplyEdge(style, BoxSides[side], Length(node, cascade, MarginSides[side]), padding: false);
        }

        // A drawn border takes one cell on every side.
        if (HasBorder(node, cascade))
        {
            style.SetBorder(Edge.All, StyleLength.Points(1));
        }

        // gaps: gap sets both axes; a declared row-gap / column-gap (even 0) overrides its axis.
        var gap = Length(node, cascade, LayoutProperties.Gap);
        if (ToEdgeLength(gap) is { } gapLength)
        {
            style.SetGap(Gutter.All, gapLength);
        }

        if (ToEdgeLength(Length(node, cascade, LayoutProperties.RowGap)) is { } rowGap)
        {
            style.SetGap(Gutter.Row, rowGap);
        }

        if (ToEdgeLength(Length(node, cascade, LayoutProperties.ColumnGap)) is { } columnGap)
        {
            style.SetGap(Gutter.Column, columnGap);
        }

        // A grid's row gap is the height of the row breaks between its rows (GridRowBreak).
        if (display == "grid")
        {
            style.SetGap(Gutter.Row, StyleLength.Points(0));
        }

        // positioning
        var position = Enum(node, cascade, LayoutProperties.Position);
        style.PositionType = position switch
        {
            "absolute" => PositionType.Absolute,
            "relative" => PositionType.Relative,
            _ => PositionType.Static,
        };

        if (position != "static")
        {
            ApplyInset(style, Edge.Left, Length(node, cascade, LayoutProperties.Left));
            ApplyInset(style, Edge.Top, Length(node, cascade, LayoutProperties.Top));
            ApplyInset(style, Edge.Right, Length(node, cascade, LayoutProperties.Right));
            ApplyInset(style, Edge.Bottom, Length(node, cascade, LayoutProperties.Bottom));
        }

        // Grid track lists are consumed per-child in ApplyGridCell, not on the container —
        // the native Yoga grid algorithm is non-functional in this port (see class remarks).
    }

    private static void ApplyDimension(Style style, Dimension axis, LengthValue length)
    {
        if (length.Unit != LengthUnit.Auto)
        {
            style.SetDimension(axis, ToSizeLength(length));
        }
    }

    private static void ApplyMinDimension(Style style, Dimension axis, LengthValue length)
    {
        if (length.Unit != LengthUnit.Auto)
        {
            style.SetMinDimension(axis, ToSizeLength(length));
        }
    }

    private static void ApplyMaxDimension(Style style, Dimension axis, LengthValue length)
    {
        if (length.Unit != LengthUnit.Auto)
        {
            style.SetMaxDimension(axis, ToSizeLength(length));
        }
    }

    private static void ApplyEdge(Style style, Edge edge, LengthValue length, bool padding)
    {
        // Margin also takes auto (centering in a flex container) and negative values; padding's
        // descriptor rejects both at parse time.
        var value = length.Unit == LengthUnit.Auto && !padding ? StyleLength.OfAuto() : ToEdgeLength(length);
        if (value is null)
        {
            return;
        }

        if (padding)
        {
            style.SetPadding(edge, value);
        }
        else
        {
            style.SetMargin(edge, value);
        }
    }

    /// <summary>Cells or a percentage as a Yoga edge length; <see langword="null"/> for auto.</summary>
    private static StyleLength? ToEdgeLength(LengthValue length) => length.Unit switch
    {
        LengthUnit.Cells => StyleLength.Points((float)length.Value),
        LengthUnit.Percent => StyleLength.Percent((float)length.Value),
        _ => null,
    };

    private static void ApplyInset(Style style, Edge edge, LengthValue length)
    {
        if (ToEdgeLength(length) is { } value)
        {
            style.SetPosition(edge, value);
        }
    }

    private static StyleSizeLength ToSizeLength(LengthValue length) => length.Unit switch
    {
        LengthUnit.Percent => StyleSizeLength.Percent((float)length.Value),
        LengthUnit.Cells => StyleSizeLength.Points((float)length.Value),
        _ => StyleSizeLength.OfAuto(),
    };

    // --- computed-value helpers -------------------------------------------------------------

    private static bool AnyNodeAffectsLayout(ITreeNode node, ICascadeResult cascade)
    {
        if (NodeAffectsLayout(node, cascade))
        {
            return true;
        }

        foreach (var child in node.Children)
        {
            if (AnyNodeAffectsLayout(child, cascade))
            {
                return true;
            }
        }

        return false;
    }

    private static bool NodeAffectsLayout(ITreeNode node, ICascadeResult cascade)
    {
        if (Enum(node, cascade, LayoutProperties.Display) != "block")
        {
            return true;
        }

        if (Enum(node, cascade, LayoutProperties.Position) != "static")
        {
            return true;
        }

        foreach (var prop in LayoutLengthProbes)
        {
            if (Length(node, cascade, prop).Unit != LengthUnit.Auto)
            {
                return true;
            }
        }

        for (var side = 0; side < BoxSides.Length; side++)
        {
            if (IsNonZero(Length(node, cascade, PaddingSides[side])) ||
                IsNonZero(Length(node, cascade, MarginSides[side])))
            {
                return true;
            }
        }

        return HasBorder(node, cascade);
    }

    private static readonly Edge[] BoxSides = [Edge.Top, Edge.Right, Edge.Bottom, Edge.Left];

    private static readonly string[] PaddingSides =
    [
        StylingProperties.PaddingTop, StylingProperties.PaddingRight, StylingProperties.PaddingBottom, StylingProperties.PaddingLeft,
    ];

    private static readonly string[] MarginSides =
    [
        StylingProperties.MarginTop, StylingProperties.MarginRight, StylingProperties.MarginBottom, StylingProperties.MarginLeft,
    ];

    /// <summary>
    /// Whether the node draws a border (any <c>border-style</c> but <c>none</c>). A registry
    /// without <c>border-style</c> draws none.
    /// </summary>
    internal static bool HasBorder(ITreeNode node, ICascadeResult cascade)
        => cascade.TryGetComputed<EnumValue>(node, StylingProperties.BorderStyle, out var style) && style.Value != "none";

    private static readonly string[] LayoutLengthProbes =
    [
        LayoutProperties.Width,
        LayoutProperties.Height,
        LayoutProperties.MinWidth,
        LayoutProperties.MaxWidth,
        LayoutProperties.MinHeight,
        LayoutProperties.MaxHeight,
    ];

    /// <summary>A padding or margin that moves something: any non-zero length, or auto.</summary>
    private static bool IsNonZero(LengthValue length)
        => length.Unit != LengthUnit.Cells || length.Value != 0;

    private static string Enum(ITreeNode node, ICascadeResult cascade, string property)
        => cascade.GetComputed<EnumValue>(node, property).Value;

    private static double Number(ITreeNode node, ICascadeResult cascade, string property)
        => cascade.GetComputed<NumberValue>(node, property).Value;

    private static LengthValue Length(ITreeNode node, ICascadeResult cascade, string property)
        => cascade.GetComputed<LengthValue>(node, property);

    private static TrackListValue TrackList(ITreeNode node, ICascadeResult cascade, string property)
        => cascade.GetComputed<TrackListValue>(node, property);

    private static double Finite(float value) => float.IsFinite(value) ? value : 0;

    /// <summary>
    /// Nearest cell, half up (Yoga's and the browsers' pixel snapping), with Yoga's 1e-4 tolerance
    /// so float noise such as 10.49999 still rounds like the 10.5 it stands for.
    /// </summary>
    private static int ToCell(double value)
        => (int)Math.Clamp(Math.Floor(value + 0.5 + 1e-4), int.MinValue, int.MaxValue);
}
