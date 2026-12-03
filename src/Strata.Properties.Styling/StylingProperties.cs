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
    /// <summary>Property name constants.</summary>
    public const string Color = "color";

    /// <inheritdoc cref="Color"/>
    public const string Background = "background";

    /// <inheritdoc cref="Color"/>
    public const string FontWeight = "font-weight";

    /// <inheritdoc cref="Color"/>
    public const string FontStyle = "font-style";

    /// <inheritdoc cref="Color"/>
    public const string TextDecoration = "text-decoration";

    /// <inheritdoc cref="Color"/>
    public const string TextAlign = "text-align";

    /// <inheritdoc cref="Color"/>
    public const string Wrap = "wrap";

    /// <inheritdoc cref="Color"/>
    public const string Overflow = "overflow";

    /// <inheritdoc cref="Color"/>
    public const string Padding = "padding";

    /// <inheritdoc cref="Color"/>
    public const string Margin = "margin";

    /// <summary>The <c>padding</c> longhands, one per side. <c>padding</c> is their shorthand.</summary>
    public const string PaddingTop = "padding-top";

    /// <inheritdoc cref="PaddingTop"/>
    public const string PaddingRight = "padding-right";

    /// <inheritdoc cref="PaddingTop"/>
    public const string PaddingBottom = "padding-bottom";

    /// <inheritdoc cref="PaddingTop"/>
    public const string PaddingLeft = "padding-left";

    /// <summary>The <c>margin</c> longhands, one per side. <c>margin</c> is their shorthand.</summary>
    public const string MarginTop = "margin-top";

    /// <inheritdoc cref="MarginTop"/>
    public const string MarginRight = "margin-right";

    /// <inheritdoc cref="MarginTop"/>
    public const string MarginBottom = "margin-bottom";

    /// <inheritdoc cref="MarginTop"/>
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

    /// <summary>Register all styling descriptors into <paramref name="registry"/>.</summary>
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
            .Select(n => new LengthPropertyDescriptor(n, zero, inherits: false, LengthSyntax.None)).ToArray();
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
    public static IPropertyRegistry CreateRegistry()
    {
        var registry = new PropertyRegistry();
        RegisterAll(registry);
        return registry;
    }
}
