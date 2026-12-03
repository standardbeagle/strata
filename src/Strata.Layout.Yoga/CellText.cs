using System.Text;
using Wcwidth;

namespace Strata.Layout.Yoga;

/// <summary>
/// Text measured in terminal cells: how many columns a string occupies, tab expansion to 8-cell
/// stops, and the line count after wrapping to a width. The layout pass sizes text leaves with
/// these, and the Spectre projection expands tabs with them, so a measured box and the drawn text
/// agree.
/// </summary>
/// <remarks>
/// Widths are per Unicode scalar (code point), from the Unicode East Asian Width and emoji tables
/// (the same <c>wcwidth</c> tables Spectre.Console uses): wide and fullwidth characters and
/// emoji-presentation emoji take 2 cells, combining marks and other zero-width characters 0, and
/// everything else 1. A control character counts as 1 cell, the visible stand-in the Spectre
/// projection draws for it by default. A ZWJ emoji sequence is measured as the sum of its parts;
/// terminals disagree on how to draw those.
/// </remarks>
public static class CellText
{
    /// <summary>The tab stop interval in cells.</summary>
    public const int TabSize = 8;

    /// <summary>The number of cells <paramref name="rune"/> occupies.</summary>
    /// <param name="rune">The Unicode scalar.</param>
    /// <returns>0, 1 or 2. A C0 or C1 control character is 1 (its drawn stand-in).</returns>
    public static int Width(Rune rune)
    {
        if (rune.Value < 0x20 || (rune.Value >= 0x7F && rune.Value <= 0x9F))
        {
            return 1;
        }

        var width = UnicodeCalculator.GetWidth(rune.Value);
        return width < 0 ? 1 : width;
    }

    /// <summary>
    /// The number of cells <paramref name="text"/> occupies on one line: the sum of its scalars'
    /// widths. Unpaired surrogates count as U+FFFD (1 cell). Newlines are not interpreted.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The total width in cells.</returns>
    public static int Width(ReadOnlySpan<char> text)
    {
        var width = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            width += Width(rune);
        }

        return width;
    }

    /// <summary>
    /// Expand tabs to spaces at <see cref="TabSize"/>-cell stops measured from the start of each
    /// line. A terminal jumps a tab to its next stop, but a renderer that measures a tab as zero
    /// cells would push the rest of the line (and any border after it) out of alignment.
    /// </summary>
    /// <param name="text">The text; columns count in cells (<see cref="Width(Rune)"/>).</param>
    /// <returns>The text with each tab replaced by 1 to <see cref="TabSize"/> spaces, or
    /// <paramref name="text"/> itself when it has no tab.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.</exception>
    public static string ExpandTabs(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!text.Contains('\t', StringComparison.Ordinal))
        {
            return text;
        }

        var sb = new StringBuilder(text.Length + TabSize);
        var column = 0;
        var i = 0;
        while (i < text.Length)
        {
            Rune.DecodeFromUtf16(text.AsSpan(i), out var rune, out var consumed);
            if (rune.Value == '\t')
            {
                var pad = TabSize - (column % TabSize);
                sb.Append(' ', pad);
                column += pad;
            }
            else
            {
                // The source chars, not the decoded rune: an unpaired surrogate passes through
                // unchanged for the caller to escape or keep.
                sb.Append(text, i, consumed);
                column = rune.Value == '\n' ? 0 : column + Width(rune);
            }

            i += consumed;
        }

        return sb.ToString();
    }

    /// <summary>
    /// Measure <paramref name="text"/> as a block of lines: its width in cells (the widest line)
    /// and its height (the number of lines). Tabs expand to 8-cell stops and every <c>\n</c>
    /// starts a line. With a <paramref name="wrapWidth"/>, a line wider than it wraps greedily at
    /// whitespace (the spaces at a break are dropped) and a word wider than the line is folded
    /// between characters; the result is never wider than <paramref name="wrapWidth"/> unless a
    /// single character is.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="wrapWidth">The line width to wrap to (values below 1 act as 1), or
    /// <see langword="null"/> not to wrap.</param>
    /// <returns>The block's width in cells and its line count; (0, 0) for empty text.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="text"/> is <see langword="null"/>.</exception>
    public static (int Width, int Height) Measure(string text, int? wrapWidth)
    {
        ArgumentNullException.ThrowIfNull(text);
        var maxWidth = 0;
        var height = 0;
        foreach (var line in Wrap(text, wrapWidth))
        {
            maxWidth = Math.Max(maxWidth, Width(line));
            height++;
        }

        return (maxWidth, height);
    }

    /// <summary>
    /// The lines <paramref name="text"/> is drawn as, the lines <see cref="Measure"/> counts: tabs
    /// expanded, split at every <c>\n</c>, and each line wider than <paramref name="wrapWidth"/>
    /// wrapped as <see cref="Measure"/> describes. Empty text is no lines.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <param name="wrapWidth">The line width to wrap to, or <see langword="null"/> not to wrap.</param>
    public static IReadOnlyList<string> Wrap(string text, int? wrapWidth)
    {
        ArgumentNullException.ThrowIfNull(text);
        var lines = new List<string>();
        if (text.Length == 0)
        {
            return lines;
        }

        var expanded = ExpandTabs(text);
        var limit = wrapWidth is { } w ? Math.Max(1, w) : int.MaxValue;
        var rest = expanded.AsSpan();
        while (true)
        {
            // Only \n breaks a line; a \r is a control character drawn as its stand-in.
            var newline = rest.IndexOf('\n');
            var line = newline < 0 ? rest : rest[..newline];
            if (Width(line) <= limit)
            {
                lines.Add(line.ToString());
            }
            else
            {
                WrapLine(line, limit, lines);
            }

            if (newline < 0)
            {
                break;
            }

            rest = rest[(newline + 1)..];
        }

        return lines;
    }

    /// <summary>Greedy wrap of one line (no newlines) to <paramref name="limit"/> cells, appended to <paramref name="output"/>.</summary>
    private static void WrapLine(ReadOnlySpan<char> line, int limit, List<string> output)
    {
        var sb = new StringBuilder();
        var current = 0;          // cells on the current visual line, trailing spaces excluded
        var pendingSpaces = 0;    // cells of spaces seen since the last word, placed only if a word follows
        var spaceStart = -1;      // where those spaces start
        var lineStart = true;     // still at the start of the source line: leading spaces are content
        var i = 0;
        while (i < line.Length)
        {
            Rune.DecodeFromUtf16(line[i..], out var rune, out var consumed);
            if (IsBreakingSpace(rune))
            {
                if (spaceStart < 0)
                {
                    spaceStart = i;
                }

                pendingSpaces += Width(rune);
                i += consumed;
                continue;
            }

            if (lineStart)
            {
                // Leading indentation is drawn: commit it, folding it if it alone overflows.
                current = FoldSpaces(pendingSpaces, limit, output);
                sb.Append(' ', current);
                pendingSpaces = 0;
                spaceStart = -1;
                lineStart = false;
            }

            // The next word: up to the next breaking space.
            var start = i;
            var wordWidth = 0;
            while (i < line.Length)
            {
                Rune.DecodeFromUtf16(line[i..], out var r, out var n);
                if (IsBreakingSpace(r))
                {
                    break;
                }

                wordWidth += Width(r);
                i += n;
            }

            if (current + pendingSpaces + wordWidth <= limit)
            {
                if (spaceStart >= 0)
                {
                    sb.Append(line[spaceStart..start]);
                }

                sb.Append(line[start..i]);
                current += pendingSpaces + wordWidth;
            }
            else
            {
                if (current > 0)
                {
                    output.Add(sb.ToString());
                    sb.Clear();
                    current = 0;
                }

                if (wordWidth <= limit)
                {
                    sb.Append(line[start..i]);
                    current = wordWidth;
                }
                else
                {
                    // Fold a word wider than the line between characters.
                    foreach (var r in line[start..i].EnumerateRunes())
                    {
                        var rw = Width(r);
                        if (current > 0 && current + rw > limit)
                        {
                            output.Add(sb.ToString());
                            sb.Clear();
                            current = 0;
                        }

                        sb.Append(r.ToString());
                        current += rw;
                    }
                }
            }

            pendingSpaces = 0;
            spaceStart = -1;
        }

        if (lineStart)
        {
            // A line of nothing but spaces wider than the limit: drawn as folded spaces.
            sb.Append(' ', FoldSpaces(pendingSpaces, limit, output));
        }

        output.Add(sb.ToString());
    }

    /// <summary>
    /// Fold <paramref name="cells"/> of leading spaces to <paramref name="limit"/>: every full line
    /// of spaces goes to <paramref name="output"/>, and the cells left for the current line are returned.
    /// </summary>
    private static int FoldSpaces(int cells, int limit, List<string> output)
    {
        while (cells > limit)
        {
            output.Add(new string(' ', limit));
            cells -= limit;
        }

        return cells;
    }

    /// <summary>A space a line may break at (Unicode Zs), other than the no-break spaces.</summary>
    private static bool IsBreakingSpace(Rune rune)
        => Rune.GetUnicodeCategory(rune) == System.Globalization.UnicodeCategory.SpaceSeparator
            && rune.Value is not (0x00A0 or 0x2007 or 0x202F);
}
