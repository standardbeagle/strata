using Strata.Core;
using Strata.Core.Properties;

namespace Strata.Properties.Styling;

/// <summary>
/// The box-layout property set consumed by the Yoga layout pass (Phase 4): flexbox and grid
/// container/item properties, sizing, positioning, and gaps. Call <see cref="RegisterAll"/>
/// to add every descriptor to an <see cref="IPropertyRegistry"/> before parsing a stylesheet
/// that drives layout.
/// </summary>
/// <remarks>
/// None of these properties inherit — layout is structural, computed per node from its own
/// declarations and its position among siblings. Lengths use <see cref="LengthValue"/> so
/// <c>auto</c>, cells, <c>%</c>, and <c>fr</c> are all expressible. Track lists
/// (<c>grid-template-columns</c>/<c>-rows</c>) parse as space-separated length tokens via
/// <see cref="TrackListValue"/>.
/// </remarks>
public static class LayoutProperties
{
    /// <summary><c>display</c>: layout mode, <c>block</c> (initial), <c>flex</c>, <c>grid</c> or <c>none</c>.</summary>
    public const string Display = "display";

    /// <summary><c>flex-direction</c>: a flex container's main axis, <c>row</c> (initial),
    /// <c>row-reverse</c>, <c>column</c> or <c>column-reverse</c>.</summary>
    public const string FlexDirection = "flex-direction";

    /// <summary>
    /// Whether a flex container breaks its items into lines: <c>nowrap</c> (initial), <c>wrap</c>,
    /// <c>wrap-reverse</c> (lines stack from the cross end). A wrapping container's lines share its
    /// free cross space equally, as CSS's initial <c>align-content: normal</c> does.
    /// </summary>
    public const string FlexWrap = "flex-wrap";

    /// <summary><c>flex-grow</c>: a flex item's share of the container's free main-axis space, a
    /// non-negative number (initial 0).</summary>
    public const string FlexGrow = "flex-grow";

    /// <summary><c>flex-shrink</c>: how much a flex item shrinks when the items overflow, a
    /// non-negative number (initial 1).</summary>
    public const string FlexShrink = "flex-shrink";

    /// <summary><c>flex-basis</c>: a flex item's main-axis size before growing or shrinking, a non-negative
    /// length (initial <c>auto</c>).</summary>
    public const string FlexBasis = "flex-basis";

    /// <summary><c>align-items</c>: cross-axis alignment of a container's items, <c>stretch</c> (initial),
    /// <c>flex-start</c>, <c>center</c>, <c>flex-end</c> or <c>baseline</c>.</summary>
    public const string AlignItems = "align-items";

    /// <summary><c>justify-content</c>: main-axis distribution of a container's items, <c>flex-start</c>
    /// (initial), <c>center</c>, <c>flex-end</c>, <c>space-between</c>, <c>space-around</c> or
    /// <c>space-evenly</c>.</summary>
    public const string JustifyContent = "justify-content";

    /// <summary><c>width</c>: the box width, a non-negative length (initial <c>auto</c>).</summary>
    public const string Width = "width";

    /// <summary><c>height</c>: the box height, a non-negative length (initial <c>auto</c>).</summary>
    public const string Height = "height";

    /// <summary><c>min-width</c>: the smallest width, a non-negative length (initial <c>auto</c>).</summary>
    public const string MinWidth = "min-width";

    /// <summary><c>max-width</c>: the largest width, a non-negative length or <c>none</c> (initial
    /// <c>auto</c>, read the same as <c>none</c>).</summary>
    public const string MaxWidth = "max-width";

    /// <summary><c>min-height</c>: the smallest height, a non-negative length (initial <c>auto</c>).</summary>
    public const string MinHeight = "min-height";

    /// <summary><c>max-height</c>: the largest height, a non-negative length or <c>none</c> (initial
    /// <c>auto</c>, read the same as <c>none</c>).</summary>
    public const string MaxHeight = "max-height";

    /// <summary><c>position</c>: positioning scheme, <c>static</c> (initial), <c>relative</c> or
    /// <c>absolute</c>.</summary>
    public const string Position = "position";

    /// <summary><c>top</c>: inset from the containing box's top edge for a positioned box, a length that may
    /// be negative (initial <c>auto</c>).</summary>
    public const string Top = "top";

    /// <summary><c>right</c>: as <see cref="Top"/>, from the right edge.</summary>
    public const string Right = "right";

    /// <summary><c>bottom</c>: as <see cref="Top"/>, from the bottom edge.</summary>
    public const string Bottom = "bottom";

    /// <summary><c>left</c>: as <see cref="Top"/>, from the left edge.</summary>
    public const string Left = "left";

    /// <summary>
    /// Paint/stacking order among overlapping siblings. Higher values paint later (on top).
    /// Does not affect flex/grid flow — only the order in which absolutely-positioned and
    /// overlay siblings are composited. Default <c>0</c>.
    /// </summary>
    public const string ZIndex = "z-index";

    /// <summary><c>gap</c>: spacing on both axes between flex or grid items, a non-negative length
    /// (initial 0). <see cref="RowGap"/> and <see cref="ColumnGap"/> override it per axis.</summary>
    public const string Gap = "gap";

    /// <summary><c>row-gap</c>: spacing between rows, a non-negative length. The initial <c>auto</c> means
    /// not set, so <see cref="Gap"/> applies.</summary>
    public const string RowGap = "row-gap";

    /// <summary><c>column-gap</c>: spacing between columns, a non-negative length. The initial <c>auto</c>
    /// means not set, so <see cref="Gap"/> applies.</summary>
    public const string ColumnGap = "column-gap";

    /// <summary><c>grid-template-columns</c>: a grid's column track sizes, space-separated lengths
    /// (cells, <c>%</c>, <c>fr</c>, <c>auto</c>); initial empty (no explicit columns).</summary>
    public const string GridTemplateColumns = "grid-template-columns";

    /// <summary><c>grid-template-rows</c>: as <see cref="GridTemplateColumns"/>, for rows.</summary>
    public const string GridTemplateRows = "grid-template-rows";

    private static readonly string[] DisplayValues = ["block", "flex", "grid", "none"];
    private static readonly string[] FlexDirectionValues = ["row", "row-reverse", "column", "column-reverse"];
    private static readonly string[] FlexWrapValues = ["nowrap", "wrap", "wrap-reverse"];
    private static readonly string[] AlignItemsValues = ["stretch", "flex-start", "center", "flex-end", "baseline"];
    private static readonly string[] JustifyContentValues =
        ["flex-start", "center", "flex-end", "space-between", "space-around", "space-evenly"];
    private static readonly string[] PositionValues = ["static", "relative", "absolute"];

    private static readonly LengthValue ZeroCells = new(0, LengthUnit.Cells);

    /// <summary>
    /// Register every layout descriptor (the properties named by this class's constants) into
    /// <paramref name="registry"/>, replacing any already registered under the same names.
    /// </summary>
    /// <param name="registry">The registry to add to.</param>
    /// <exception cref="ArgumentNullException"><paramref name="registry"/> is <see langword="null"/>.</exception>
    public static void RegisterAll(IPropertyRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Register(new EnumPropertyDescriptor(Display, "block", inherits: false, DisplayValues));
        registry.Register(new EnumPropertyDescriptor(FlexDirection, "row", inherits: false, FlexDirectionValues));
        registry.Register(new EnumPropertyDescriptor(FlexWrap, "nowrap", inherits: false, FlexWrapValues));
        registry.Register(new EnumPropertyDescriptor(AlignItems, "stretch", inherits: false, AlignItemsValues));
        registry.Register(new EnumPropertyDescriptor(JustifyContent, "flex-start", inherits: false, JustifyContentValues));
        registry.Register(new EnumPropertyDescriptor(Position, "static", inherits: false, PositionValues));

        // CSS Flexbox: flex-grow and flex-shrink take no negative numbers.
        registry.Register(new NumberPropertyDescriptor(FlexGrow, 0, inherits: false, minimum: 0));
        registry.Register(new NumberPropertyDescriptor(FlexShrink, 1, inherits: false, minimum: 0));
        registry.Register(new NumberPropertyDescriptor(ZIndex, 0, inherits: false));

        // CSS value ranges: sizes, flex-basis, padding and gaps are non-negative; insets (and margin,
        // in StylingProperties) may be negative; max-* take "none"; "fr" is only for track lists.
        registry.Register(new LengthPropertyDescriptor(FlexBasis, LengthValue.Auto, inherits: false, LengthSyntax.None));
        registry.Register(new LengthPropertyDescriptor(Width, LengthValue.Auto, inherits: false, LengthSyntax.None));
        registry.Register(new LengthPropertyDescriptor(Height, LengthValue.Auto, inherits: false, LengthSyntax.None));
        registry.Register(new LengthPropertyDescriptor(MinWidth, LengthValue.Auto, inherits: false, LengthSyntax.None));
        registry.Register(new LengthPropertyDescriptor(MaxWidth, LengthValue.Auto, inherits: false, LengthSyntax.NoneKeyword));
        registry.Register(new LengthPropertyDescriptor(MinHeight, LengthValue.Auto, inherits: false, LengthSyntax.None));
        registry.Register(new LengthPropertyDescriptor(MaxHeight, LengthValue.Auto, inherits: false, LengthSyntax.NoneKeyword));

        registry.Register(new LengthPropertyDescriptor(Top, LengthValue.Auto, inherits: false, LengthSyntax.Negative));
        registry.Register(new LengthPropertyDescriptor(Right, LengthValue.Auto, inherits: false, LengthSyntax.Negative));
        registry.Register(new LengthPropertyDescriptor(Bottom, LengthValue.Auto, inherits: false, LengthSyntax.Negative));
        registry.Register(new LengthPropertyDescriptor(Left, LengthValue.Auto, inherits: false, LengthSyntax.Negative));

        // row-gap / column-gap start as auto ("not set": CSS's "normal"), so an explicit 0 can
        // override a non-zero gap.
        registry.Register(new LengthPropertyDescriptor(Gap, ZeroCells, inherits: false, LengthSyntax.None));
        registry.Register(new LengthPropertyDescriptor(RowGap, LengthValue.Auto, inherits: false, LengthSyntax.None));
        registry.Register(new LengthPropertyDescriptor(ColumnGap, LengthValue.Auto, inherits: false, LengthSyntax.None));

        registry.Register(new TrackListPropertyDescriptor(GridTemplateColumns));
        registry.Register(new TrackListPropertyDescriptor(GridTemplateRows));
    }
}
