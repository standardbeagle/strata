using Strata.Properties.Styling;
using TgColor = Terminal.Gui.Drawing.Color;

namespace Strata.Render.TerminalGui;

/// <summary>
/// Maps Strata <see cref="ColorValue"/> onto Terminal.Gui <see cref="TgColor"/>.
/// </summary>
/// <remarks>
/// Terminal.Gui owns terminal capability detection and color downgrade — we hand it a 24-bit
/// color and let its driver degrade as the terminal requires. A cell holds one opaque color, so a
/// partially transparent color is blended (source-over) with the color behind it: a background
/// with the resolved background of the node's ancestors, a text or border color with the node's
/// resolved background. Behind everything is Terminal.Gui's default background, black
/// (<see cref="DefaultBackground"/>). A fully transparent color is "no color": the fallback.
/// </remarks>
internal static class TerminalGuiColorMap
{
    /// <summary>The background the projection draws when no node sets one.</summary>
    public static ColorValue DefaultBackground { get; } = new(0, 0, 0);

    /// <summary>An opaque color as a Terminal.Gui color.</summary>
    public static TgColor ToTerminalGui(ColorValue value) => new(value.R, value.G, value.B);

    /// <summary>
    /// <paramref name="value"/> drawn over the opaque <paramref name="backdrop"/>, or
    /// <paramref name="fallback"/> when it is fully transparent.
    /// </summary>
    public static TgColor ToTerminalGui(ColorValue value, ColorValue backdrop, TgColor fallback)
        => value.A == 0 ? fallback : ToTerminalGui(Over(value, backdrop));

    /// <summary>Source-over: <paramref name="value"/> mixed with the opaque <paramref name="backdrop"/> by its alpha.</summary>
    public static ColorValue Over(ColorValue value, ColorValue backdrop)
    {
        if (value.A == 255)
        {
            return value;
        }

        var a = value.A / 255d;
        return new ColorValue(Mix(value.R, backdrop.R, a), Mix(value.G, backdrop.G, a), Mix(value.B, backdrop.B, a));
    }

    private static byte Mix(byte front, byte back, double alpha)
        => (byte)Math.Clamp(Math.Round((front * alpha) + (back * (1 - alpha)), MidpointRounding.AwayFromZero), 0, 255);
}
