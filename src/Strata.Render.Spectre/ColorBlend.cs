using Strata.Properties.Styling;

namespace Strata.Render.Spectre;

/// <summary>
/// Source-over compositing of a partially transparent <see cref="ColorValue"/> onto the color
/// behind it, the way a terminal cell can show it: one opaque color.
/// </summary>
internal static class ColorBlend
{
    /// <summary>
    /// <paramref name="color"/> drawn over <paramref name="backdrop"/>: the opaque color itself, no
    /// color (<see langword="null"/>) when it is fully transparent, or the two mixed by its alpha.
    /// With no backdrop (the terminal's default, which is unknown) and no
    /// <paramref name="terminalBackground"/> to stand for it, a color at least half opaque draws
    /// opaque and a more transparent one draws nothing.
    /// </summary>
    public static ColorValue? Over(ColorValue color, ColorValue? backdrop, ColorValue? terminalBackground)
    {
        if (color.A == 0)
        {
            return null;
        }

        if (color.A == 255)
        {
            return color;
        }

        var behind = backdrop ?? terminalBackground;
        if (behind is not { } b)
        {
            return color.A >= 128 ? color with { A = 255 } : null;
        }

        var a = color.A / 255d;
        return new ColorValue(Mix(color.R, b.R, a), Mix(color.G, b.G, a), Mix(color.B, b.B, a));
    }

    private static byte Mix(byte front, byte back, double alpha)
        => (byte)Math.Clamp(Math.Round((front * alpha) + (back * (1 - alpha)), MidpointRounding.AwayFromZero), 0, 255);
}
