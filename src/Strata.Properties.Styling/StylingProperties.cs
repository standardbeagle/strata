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
/// (<c>background</c>, <c>overflow</c>, <c>padding</c>, <c>margin</c>) do not.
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

        registry.Register(new LengthPropertyDescriptor(
            Padding, new LengthValue(0, LengthUnit.Cells), inherits: false, LengthSyntax.None));

        registry.Register(new LengthPropertyDescriptor(
            Margin, new LengthValue(0, LengthUnit.Cells), inherits: false, LengthSyntax.Negative));
    }

    /// <summary>Create a fresh registry pre-populated with every styling descriptor.</summary>
    public static IPropertyRegistry CreateRegistry()
    {
        var registry = new PropertyRegistry();
        RegisterAll(registry);
        return registry;
    }
}
