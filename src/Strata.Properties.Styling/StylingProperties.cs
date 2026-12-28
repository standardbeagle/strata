using Strata.Core;
using Strata.Core.Properties;

namespace Strata.Properties.Styling;

/// <summary>
/// The common styling property set. Call <see cref="RegisterAll"/> to add every descriptor
/// to an <see cref="IPropertyRegistry"/> before parsing a styling stylesheet.
/// </summary>
/// <remarks>
/// Inheritance follows CSS conventions where they make sense for a terminal:
/// text-affecting properties (<c>color</c>, <c>font-weight</c>, <c>font-style</c>,
/// <c>text-decoration</c>, <c>text-align</c>, <c>wrap</c>) inherit; box properties
/// (<c>background</c>, <c>overflow</c>, the <c>padding-*</c>, <c>margin-*</c> and <c>border-*</c>
/// longhands) do not. <c>padding</c>, <c>margin</c> and <c>border</c> are shorthands
/// (<see cref="IShorthandPropertyDescriptor"/>): a stylesheet parser stores their longhands, so
/// read <c>padding-left</c>, not <c>padding</c>.
/// <c>text-decoration</c> is the one deliberate difference: CSS does not inherit it but draws an
/// ancestor's decoration through its descendants' text, which a terminal can only express by
/// inheriting it — so here a descendant can turn it off with <c>none</c>, which CSS cannot.
/// </remarks>
public static class StylingProperties
{
    /// <summary><c>color</c>: the text (foreground) color, a <see cref="ColorValue"/>. Inherits; initial
    /// <c>transparent</c>, which leaves the terminal's default foreground.</summary>
    public const string Color = "color";

    /// <summary><c>background</c>: the background color, a <see cref="ColorValue"/>. Does not inherit;
    /// initial <c>transparent</c> (no background drawn).</summary>
    public const string Background = "background";

    /// <summary><c>font-weight</c>: <c>normal</c> (initial) or <c>bold</c>; CSS numbers 100–500 and
    /// <c>lighter</c> read as <c>normal</c>, 600–900 and <c>bolder</c> as <c>bold</c>. Inherits.</summary>
    public const string FontWeight = "font-weight";

    /// <summary><c>font-style</c>: <c>normal</c> (initial) or <c>italic</c> (<c>oblique</c> reads as
    /// <c>italic</c>). Inherits.</summary>
    public const string FontStyle = "font-style";

    /// <summary><c>text-decoration</c>: <c>none</c> (initial), <c>underline</c> or <c>strikethrough</c>
    /// (<c>line-through</c> reads as <c>strikethrough</c>). Inherits, unlike CSS (see the class remarks).</summary>
    public const string TextDecoration = "text-decoration";

    /// <summary><c>text-align</c>: <c>left</c> (initial), <c>right</c> or <c>center</c>. Inherits.</summary>
    public const string TextAlign = "text-align";

    /// <summary><c>wrap</c>: <c>wrap</c> (initial) wraps text at whitespace to the width available;
    /// <c>nowrap</c> keeps one line per line break. Inherits.</summary>
    public const string Wrap = "wrap";

    /// <summary><c>overflow</c>: <c>visible</c> (initial), <c>hidden</c> or <c>ellipsis</c>. Does not inherit.</summary>
    public const string Overflow = "overflow";

    /// <summary><c>padding</c>: shorthand for the four <c>padding-*</c> longhands, 1 to 4 non-negative
    /// lengths in CSS order. The cascade stores only the longhands.</summary>
    public const string Padding = "padding";

    /// <summary><c>margin</c>: shorthand for the four <c>margin-*</c> longhands, 1 to 4 lengths (negative
    /// allowed) in CSS order. The cascade stores only the longhands.</summary>
    public const string Margin = "margin";

    /// <summary><c>padding-top</c>: non-negative inner spacing on the top side, in cells or percent.
    /// Initial 0; does not inherit. Set by the <see cref="Padding"/> shorthand.</summary>
    public const string PaddingTop = "padding-top";

    /// <summary><c>padding-right</c>: as <see cref="PaddingTop"/>, for the right side.</summary>
    public const string PaddingRight = "padding-right";

    /// <summary><c>padding-bottom</c>: as <see cref="PaddingTop"/>, for the bottom side.</summary>
    public const string PaddingBottom = "padding-bottom";

    /// <summary><c>padding-left</c>: as <see cref="PaddingTop"/>, for the left side.</summary>
    public const string PaddingLeft = "padding-left";

    /// <summary><c>margin-top</c>: outer spacing on the top side, in cells or percent; may be negative.
    /// Initial 0; does not inherit. Set by the <see cref="Margin"/> shorthand.</summary>
    public const string MarginTop = "margin-top";

    /// <summary><c>margin-right</c>: as <see cref="MarginTop"/>, for the right side.</summary>
    public const string MarginRight = "margin-right";

    /// <summary><c>margin-bottom</c>: as <see cref="MarginTop"/>, for the bottom side.</summary>
    public const string MarginBottom = "margin-bottom";

    /// <summary><c>margin-left</c>: as <see cref="MarginTop"/>, for the left side.</summary>
    public const string MarginLeft = "margin-left";

    /// <summary>
    /// The box border's line: <c>none</c> (initial), <c>solid</c>, <c>double</c>, <c>dashed</c>,
    /// <c>dotted</c>, and the terminal styles <c>rounded</c>, <c>heavy</c> and <c>ascii</c>.
    /// <c>hidden</c> reads as <c>none</c>; <c>groove</c>, <c>ridge</c>, <c>inset</c> and
    /// <c>outset</c> read as <c>solid</c>. Any style but <c>none</c> takes one cell on every side.
    /// </summary>
    public const string BorderStyle = "border-style";

    /// <summary>
    /// The border's color. The initial <c>transparent</c> draws the border in the element's own
    /// <c>color</c>, as CSS's initial <c>currentcolor</c> does.
    /// </summary>
    public const string BorderColor = "border-color";

    /// <summary>
    /// Shorthand for <see cref="BorderStyle"/> and <see cref="BorderColor"/>: a style, a color and
    /// a width, each optional, in any order. A terminal border is one cell wide, so the width
    /// (<c>thin</c>, <c>medium</c>, <c>thick</c> or a number of cells) only matters when it is 0,
    /// which draws no border (<c>border-style: none</c>).
    /// </summary>
    public const string Border = "border";

    /// <summary>The longhand values <see cref="BorderStyle"/> accepts, in canonical spelling.</summary>
    public static IReadOnlyList<string> BorderStyles { get; } =
        ["none", "solid", "double", "dashed", "dotted", "rounded", "heavy", "ascii"];

    private static readonly string[] TextAlignValues = ["left", "right", "center"];
    private static readonly string[] FontWeightValues = ["normal", "bold"];
    private static readonly string[] FontStyleValues = ["normal", "italic"];
    private static readonly string[] TextDecorationValues = ["none", "underline", "strikethrough"];
    // CSS spellings accepted for Strata's terminal keywords. A terminal has two weights, so the
    // CSS numeric scale splits at 600 (where CSS's own "bolder" fallback treats a face as bold).
    private static readonly Dictionary<string, string> FontWeightAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["100"] = "normal", ["200"] = "normal", ["300"] = "normal", ["400"] = "normal", ["500"] = "normal",
        ["600"] = "bold", ["700"] = "bold", ["800"] = "bold", ["900"] = "bold",
        ["lighter"] = "normal", ["bolder"] = "bold",
    };

    private static readonly Dictionary<string, string> FontStyleAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["oblique"] = "italic",
    };

    private static readonly Dictionary<string, string> TextDecorationAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["line-through"] = "strikethrough",
    };

    private static readonly Dictionary<string, string> BorderStyleAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["hidden"] = "none",
        ["groove"] = "solid", ["ridge"] = "solid", ["inset"] = "solid", ["outset"] = "solid",
    };

    private static readonly string[] WrapValues = ["wrap", "nowrap"];
    private static readonly string[] OverflowValues = ["visible", "hidden", "ellipsis"];

    /// <summary>
    /// Register every styling descriptor (the properties named by this class's constants) into
    /// <paramref name="registry"/>, replacing any already registered under the same names.
    /// </summary>
    /// <param name="registry">The registry to add to.</param>
    /// <exception cref="ArgumentNullException"><paramref name="registry"/> is <see langword="null"/>.</exception>
    public static void RegisterAll(IPropertyRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        // The initial color is "none": the terminal's own default foreground (CSS's CanvasText),
        // so unstyled text emits no SGR color and reads correctly on light and dark themes.
        registry.Register(new ColorPropertyDescriptor(Color, ColorValue.Transparent, inherits: true));
        registry.Register(new ColorPropertyDescriptor(Background, ColorValue.Transparent, inherits: false));

        registry.Register(new EnumPropertyDescriptor(
            FontWeight, initial: "normal", inherits: true, allowedValues: FontWeightValues, aliases: FontWeightAliases));

        registry.Register(new EnumPropertyDescriptor(
            FontStyle, initial: "normal", inherits: true, allowedValues: FontStyleValues, aliases: FontStyleAliases));

        registry.Register(new EnumPropertyDescriptor(
            TextDecoration, initial: "none", inherits: true, allowedValues: TextDecorationValues, aliases: TextDecorationAliases));

        // text-align drives grid column alignment in the Spectre projection (right-align
        // numeric columns). It inherits, as in CSS: "Table { text-align: right }" aligns every cell.
        registry.Register(new EnumPropertyDescriptor(
            TextAlign, initial: "left", inherits: true, allowedValues: TextAlignValues));

        registry.Register(new EnumPropertyDescriptor(
            Wrap, initial: "wrap", inherits: true, allowedValues: WrapValues));

        registry.Register(new EnumPropertyDescriptor(
            Overflow, initial: "visible", inherits: false, allowedValues: OverflowValues));

        // padding and margin are shorthands (1 to 4 values, CSS order) for their four sides.
        var zero = new LengthValue(0, LengthUnit.Cells);
        var padding = new[] { PaddingTop, PaddingRight, PaddingBottom, PaddingLeft }
            .Select(n => new LengthPropertyDescriptor(n, zero, inherits: false, LengthSyntax.NoAuto)).ToArray();
        var margin = new[] { MarginTop, MarginRight, MarginBottom, MarginLeft }
            .Select(n => new LengthPropertyDescriptor(n, zero, inherits: false, LengthSyntax.Negative)).ToArray();
        foreach (var side in padding.Concat(margin))
        {
            registry.Register(side);
        }

        registry.Register(new BoxShorthandPropertyDescriptor(Padding, padding[0], padding[1], padding[2], padding[3]));
        registry.Register(new BoxShorthandPropertyDescriptor(Margin, margin[0], margin[1], margin[2], margin[3]));

        var borderStyle = new EnumPropertyDescriptor(
            BorderStyle, initial: "none", inherits: false, allowedValues: BorderStyles, aliases: BorderStyleAliases);
        var borderColor = new ColorPropertyDescriptor(BorderColor, ColorValue.Transparent, inherits: false);
        registry.Register(borderStyle);
        registry.Register(borderColor);
        registry.Register(new BorderShorthandPropertyDescriptor(Border, borderStyle, borderColor));
    }

    /// <summary>Create a fresh registry pre-populated with every styling descriptor.</summary>
    /// <returns>A new <see cref="PropertyRegistry"/> holding the styling properties only (not
    /// <see cref="LayoutProperties"/>).</returns>
    public static IPropertyRegistry CreateRegistry()
    {
        var registry = new PropertyRegistry();
        RegisterAll(registry);
        return registry;
    }
}
