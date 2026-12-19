using System.Text;
using Spectre.Console;
using Spectre.Console.Rendering;
using Strata.Core.Properties;
using Strata.Layout.Yoga;
using Strata.Properties.Styling;

namespace Strata.Render.Spectre;

/// <summary>
/// A styled tree drawn at the rectangles a <see cref="LayoutResult"/> gave it, on a grid of terminal
/// cells: every node paints its box where the layout put it, so flex rows, padding, margins, sizes
/// and positions come out as laid out.
/// </summary>
/// <remarks>
/// <para>Each node paints, in order: its <c>background</c> over its whole box, its border (a CSS
/// <c>border</c>, or a dialog's titled rounded frame), then its text (a leaf) or its children (a
/// container). Children paint in document order, then the <c>position: absolute</c> ones in
/// ascending <c>z-index</c>, so a later or higher box covers what it overlaps. A
/// <c>display: none</c> node and its subtree paint nothing. A dialog first clears its box, as a window
/// covers what is under it.</para>
/// <para>A leaf's text starts at its content box (inside its border and padding), wraps to the
/// content width unless <c>wrap: nowrap</c>, and is aligned in it by <c>text-align</c>. Text that
/// does not fit spills past the box (CSS <c>overflow: visible</c>); <c>overflow: hidden</c> clips the
/// node's text and every descendant to its padding box, and <c>overflow: ellipsis</c> clips the same
/// way and ends each of its own cut lines with <c>…</c>.</para>
/// <para>A partially transparent color is blended with the color already in the cell (see
/// <see cref="ColorBlend"/>): a background with the background behind it, a text or border color
/// with the background of its cell.</para>
/// <para>Characters are placed by Unicode scalar, measured with <see cref="CellText.Width(System.Text.Rune)"/>
/// like the layout pass: a wide character takes two cells, a zero-width one joins the cell before
/// it, and painting over half of a wide character blanks the other half. Text arrives already
/// sanitised by the projection. Rows are written with trailing empty cells trimmed.</para>
/// </remarks>
internal sealed class LayoutCanvas(SpectreProjection projection, ITreeNode root, ICascadeResult cascade, LayoutResult layout)
    : Renderable
{
    protected override Measurement Measure(RenderOptions options, int maxWidth)
    {
        var width = Paint(maxWidth, options.Unicode).UsedWidth;
        return new Measurement(width, width);
    }

    protected override IEnumerable<Segment> Render(RenderOptions options, int maxWidth)
    {
        var grid = Paint(maxWidth, options.Unicode);
        var height = Math.Max(grid.Height, Math.Max(0, layout.GetRect(root).Bottom));
        for (var y = 0; y < height; y++)
        {
            foreach (var segment in grid.RowSegments(y, projection.ColorSystem))
            {
                yield return segment;
            }

            yield return Segment.LineBreak;
        }
    }

    private CellGrid Paint(int width, bool unicode)
    {
        var grid = new CellGrid(Math.Max(0, width));
        var clip = new Rect(0, 0, grid.Width, int.MaxValue);
        var pending = new Stack<(ITreeNode Node, Rect Clip)>();
        pending.Push((root, clip));

        // Iterative, so tree depth never becomes stack depth.
        while (pending.Count > 0)
        {
            var (node, nodeClip) = pending.Pop();
            if (IsHidden(node))
            {
                continue;
            }

            var childClip = PaintNode(grid, node, nodeClip, unicode);

            // Push in reverse paint order: in-flow children in document order, then absolute ones by
            // z-index (OrderBy is stable, so equal z-indexes keep document order).
            var children = node.Children.ToList();
            var ordered = children.Where(c => !IsAbsolute(c))
                .Concat(children.Where(IsAbsolute).OrderBy(ZIndex))
                .ToList();
            for (var i = ordered.Count - 1; i >= 0; i--)
            {
                pending.Push((ordered[i], childClip));
            }
        }

        return grid;
    }

    /// <summary>Paint one node's box and, for a leaf, its text; returns the clip its children paint in.</summary>
    private Rect PaintNode(CellGrid grid, ITreeNode node, Rect clip, bool unicode)
    {
        var rect = layout.GetRect(node);
        var style = CellStyleOf(node);
        var isDialog = SpectreProjection.IsDialog(node);
        var border = isDialog ? BoxBorder.Rounded : SpectreProjection.BorderOf(node, cascade);
        if (border is not null && !unicode)
        {
            border = BoxBorder.Ascii;
        }

        // A dialog floats over what is under it, like a window: its box is cleared first.
        if (isDialog)
        {
            grid.Clear(rect, clip);
        }

        if (style.Background.A != 0)
        {
            grid.Fill(rect, clip, style.Background, projection.TerminalBackground);
        }

        if (border is not null && rect.Width >= 2 && rect.Height >= 2)
        {
            var color = isDialog ? (ColorValue?)null : BorderColor(node);
            PaintBorder(grid, rect, clip, border, color, isDialog ? projection.DrawnTitle(node) : null);
        }

        var frame = border is null ? 0 : 1;
        var overflow = Overflow(node);
        var inner = overflow == "visible"
            ? clip
            : Intersect(clip, new Rect(rect.X + frame, rect.Y + frame, rect.Width - (2 * frame), rect.Height - (2 * frame)));

        if (!node.Children.Any())
        {
            PaintText(grid, node, rect, inner, style, frame + (isDialog ? DialogChromeCascade.Inset - 1 : 0), overflow == "ellipsis");
        }

        return inner;
    }

    private void PaintText(CellGrid grid, ITreeNode node, Rect rect, Rect clip, CellStyle style, int inset, bool ellipsis)
    {
        var text = projection.DrawnText(node);
        if (text.Length == 0)
        {
            return;
        }

        var parentWidth = node.Parent is { } parent ? layout.GetRect(parent).Width : rect.Width;
        var left = rect.X + inset + Padding(node, StylingProperties.PaddingLeft, parentWidth);
        var top = rect.Y + inset + Padding(node, StylingProperties.PaddingTop, parentWidth);
        var contentWidth = rect.Width - (2 * inset)
            - Padding(node, StylingProperties.PaddingLeft, parentWidth)
            - Padding(node, StylingProperties.PaddingRight, parentWidth);

        // A box the layout gave no width (one laid out without measuring text) does not wrap: its
        // text is drawn on one line per \n, spilling from the box's corner.
        var wraps = rect.Width > 0 && Keyword(node, StylingProperties.Wrap) != "nowrap";
        var lines = CellText.Wrap(text, wraps ? Math.Max(1, contentWidth) : null);
        var align = Keyword(node, StylingProperties.TextAlign);
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var lineWidth = CellText.Width(line);
            var x = left + (align switch
            {
                "right" => Math.Max(0, contentWidth - lineWidth),
                "center" => Math.Max(0, (contentWidth - lineWidth) / 2),
                _ => 0,
            });

            var room = clip.Right - x;
            if (ellipsis && lineWidth > room && room >= 1)
            {
                line = Truncate(line, room - 1) + "…";
            }

            grid.PutText(x, top + i, line, style, rect, clip, projection.TerminalBackground);
        }
    }

    private void PaintBorder(CellGrid grid, Rect rect, Rect clip, BoxBorder border, ColorValue? color, string? title)
    {
        var right = rect.Right - 1;
        var bottom = rect.Bottom - 1;
        var top = border.GetPart(BoxBorderPart.Top);
        grid.PutGlyph(rect.X, rect.Y, border.GetPart(BoxBorderPart.TopLeft), color, clip, projection.TerminalBackground);
        grid.PutGlyph(right, rect.Y, border.GetPart(BoxBorderPart.TopRight), color, clip, projection.TerminalBackground);
        grid.PutGlyph(rect.X, bottom, border.GetPart(BoxBorderPart.BottomLeft), color, clip, projection.TerminalBackground);
        grid.PutGlyph(right, bottom, border.GetPart(BoxBorderPart.BottomRight), color, clip, projection.TerminalBackground);
        for (var x = rect.X + 1; x < right; x++)
        {
            grid.PutGlyph(x, rect.Y, top, color, clip, projection.TerminalBackground);
            grid.PutGlyph(x, bottom, border.GetPart(BoxBorderPart.Bottom), color, clip, projection.TerminalBackground);
        }

        for (var y = rect.Y + 1; y < bottom; y++)
        {
            grid.PutGlyph(rect.X, y, border.GetPart(BoxBorderPart.Left), color, clip, projection.TerminalBackground);
            grid.PutGlyph(right, y, border.GetPart(BoxBorderPart.Right), color, clip, projection.TerminalBackground);
        }

        // A dialog's title sits in its top edge after one rule cell, as Spectre's panel header does,
        // cut with an ellipsis to leave a rule cell and the corner after it.
        if (title is not null && rect.Width > 4)
        {
            var line = title.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\n', ' ').Trim();
            var room = rect.Width - DialogChromeCascade.TitleChrome;
            if (CellText.Width(line) > room)
            {
                line = Truncate(line, room - 1) + "…";
            }

            grid.PutText(rect.X + 2, rect.Y, line, new CellStyle(ColorValue.Transparent, ColorValue.Transparent, Decoration.None), rect, clip, projection.TerminalBackground);
        }
    }

    /// <summary>The longest prefix of <paramref name="text"/> that fits in <paramref name="cells"/>.</summary>
    private static string Truncate(string text, int cells)
    {
        var sb = new StringBuilder();
        var used = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            var width = CellText.Width(rune);
            if (used + width > cells)
            {
                break;
            }

            sb.Append(rune.ToString());
            used += width;
        }

        return sb.ToString();
    }

    private static Rect Intersect(Rect a, Rect b)
    {
        var x = Math.Max(a.X, b.X);
        var y = Math.Max(a.Y, b.Y);
        var right = Math.Min(a.Right, b.Right);
        var bottom = Math.Min((long)a.Y + a.Height, (long)b.Y + b.Height);
        return new Rect(x, y, Math.Max(0, right - x), (int)Math.Max(0, bottom - y));
    }

    private CellStyle CellStyleOf(ITreeNode node)
    {
        var decoration = Decoration.None;
        if (Keyword(node, StylingProperties.FontWeight) == "bold")
        {
            decoration |= Decoration.Bold;
        }

        if (Keyword(node, StylingProperties.FontStyle) == "italic")
        {
            decoration |= Decoration.Italic;
        }

        decoration |= Keyword(node, StylingProperties.TextDecoration) switch
        {
            "underline" => Decoration.Underline,
            "strikethrough" => Decoration.Strikethrough,
            _ => Decoration.None,
        };

        return new CellStyle(ColorOf(node, StylingProperties.Color), ColorOf(node, StylingProperties.Background), decoration);
    }

    /// <summary>The border's color: <c>border-color</c>, or the node's <c>color</c> when that is unset (CSS's currentcolor).</summary>
    private ColorValue? BorderColor(ITreeNode node)
    {
        var color = ColorOf(node, StylingProperties.BorderColor);
        return color.A != 0 ? color : ColorOf(node, StylingProperties.Color);
    }

    private ColorValue ColorOf(ITreeNode node, string property)
        => cascade.TryGetComputed<ColorValue>(node, property, out var color) ? color : ColorValue.Transparent;

    private string Keyword(ITreeNode node, string property)
        => cascade.TryGetComputed<EnumValue>(node, property, out var value) ? value.Value : string.Empty;

    private string Overflow(ITreeNode node)
    {
        var value = Keyword(node, StylingProperties.Overflow);
        return value is "hidden" or "ellipsis" ? value : "visible";
    }

    private bool IsHidden(ITreeNode node) => Keyword(node, LayoutProperties.Display) == "none";

    private bool IsAbsolute(ITreeNode node) => Keyword(node, LayoutProperties.Position) == "absolute";

    private double ZIndex(ITreeNode node)
        => cascade.TryGetComputed<NumberValue>(node, LayoutProperties.ZIndex, out var z) ? z.Value : 0d;

    /// <summary>A padding longhand in cells; a percentage is of the parent's width, as CSS resolves it.</summary>
    private int Padding(ITreeNode node, string side, int parentWidth)
    {
        if (!cascade.TryGetComputed<LengthValue>(node, side, out var p))
        {
            return 0;
        }

        return p.Unit switch
        {
            LengthUnit.Cells => Math.Max(0, (int)p.Value),
            LengthUnit.Percent => Math.Max(0, (int)Math.Round(parentWidth * p.Value / 100, MidpointRounding.AwayFromZero)),
            _ => 0,
        };
    }
}

/// <summary>The colors and decoration a node draws its text with, before blending.</summary>
internal readonly record struct CellStyle(ColorValue Foreground, ColorValue Background, Decoration Decoration);

/// <summary>
/// The cells <see cref="LayoutCanvas"/> paints into: a fixed width, as many rows as are painted.
/// </summary>
internal sealed class CellGrid(int width)
{
    private readonly List<Cell?[]> _rows = new();

    public int Width { get; } = width;

    /// <summary>The rows painted (the lowest painted row + 1).</summary>
    public int Height => _rows.Count;

    /// <summary>The columns painted (the rightmost painted cell + 1).</summary>
    public int UsedWidth { get; private set; }

    /// <summary>Lay <paramref name="color"/> over every cell of <paramref name="area"/> inside <paramref name="clip"/>.</summary>
    public void Fill(Rect area, Rect clip, ColorValue color, ColorValue? terminalBackground)
    {
        var x0 = Math.Max(Math.Max(area.X, clip.X), 0);
        var y0 = Math.Max(Math.Max(area.Y, clip.Y), 0);
        var x1 = Math.Min(Math.Min(area.Right, clip.Right), Width);
        var y1 = (int)Math.Min(Math.Min((long)area.Y + area.Height, (long)clip.Y + clip.Height), int.MaxValue);
        for (var y = y0; y < y1; y++)
        {
            var row = RowAt(y);
            for (var x = x0; x < x1; x++)
            {
                var cell = row[x] ?? Cell.Blank;
                var background = ColorBlend.Over(color, cell.Background, terminalBackground) ?? cell.Background;
                if (color.A == 255)
                {
                    // An opaque box covers what was under it.
                    Unsplit(row, x);
                    row[x] = Cell.Blank with { Background = background };
                }
                else
                {
                    row[x] = cell with { Background = background };
                }

                Touch(x);
            }
        }
    }

    /// <summary>Blank every cell of <paramref name="area"/> inside <paramref name="clip"/>.</summary>
    public void Clear(Rect area, Rect clip)
    {
        var x0 = Math.Max(Math.Max(area.X, clip.X), 0);
        var y0 = Math.Max(Math.Max(area.Y, clip.Y), 0);
        var x1 = Math.Min(Math.Min(area.Right, clip.Right), Width);
        var y1 = (int)Math.Min(Math.Min((long)area.Y + area.Height, (long)clip.Y + clip.Height), int.MaxValue);
        for (var y = y0; y < y1 && y < _rows.Count; y++)
        {
            var row = _rows[y];
            for (var x = x0; x < x1; x++)
            {
                Unsplit(row, x);
                row[x] = null;
            }
        }
    }

    /// <summary>One border glyph at (<paramref name="x"/>, <paramref name="y"/>), in <paramref name="color"/> over the cell's background.</summary>
    public void PutGlyph(int x, int y, string glyph, ColorValue? color, Rect clip, ColorValue? terminalBackground)
    {
        if (!Inside(x, y, clip))
        {
            return;
        }

        var row = RowAt(y);
        var cell = row[x] ?? Cell.Blank;
        var foreground = color is { } c ? ColorBlend.Over(c, cell.Background, terminalBackground) : null;
        Unsplit(row, x);
        row[x] = new Cell(glyph, 1, foreground, cell.Background, Decoration.None);
        Touch(x);
    }

    /// <summary>
    /// One line of text from (<paramref name="x"/>, <paramref name="y"/>), cut at
    /// <paramref name="clip"/>. A cell outside the node's own <paramref name="box"/> (which its
    /// background fill did not cover) takes the node's background here.
    /// </summary>
    public void PutText(int x, int y, string line, CellStyle style, Rect box, Rect clip, ColorValue? terminalBackground)
    {
        if (y < clip.Y || y - clip.Y >= clip.Height || y < 0)
        {
            return;
        }

        var column = x;
        foreach (var rune in line.EnumerateRunes())
        {
            var cells = CellText.Width(rune);
            if (cells == 0)
            {
                JoinPrevious(y, column, x, clip, rune);
                continue;
            }

            if (column >= clip.Right || column + cells > Width)
            {
                return;
            }

            if (column < clip.X || column < 0)
            {
                column += cells;
                continue;
            }

            var row = RowAt(y);
            for (var c = column; c < column + cells; c++)
            {
                Unsplit(row, c);
            }

            var under = row[column] ?? Cell.Blank;
            var background = under.Background;
            if (style.Background.A != 0 && !Contains(box, column, y))
            {
                background = ColorBlend.Over(style.Background, background, terminalBackground) ?? background;
            }

            var foreground = ColorBlend.Over(style.Foreground, background, terminalBackground);
            row[column] = new Cell(rune.ToString(), cells, foreground, background, style.Decoration);
            if (cells == 2)
            {
                row[column + 1] = new Cell(string.Empty, 0, foreground, background, style.Decoration);
            }

            Touch(column + cells - 1);
            column += cells;
        }
    }

    /// <summary>Row <paramref name="y"/> as segments, trailing empty cells trimmed.</summary>
    public IEnumerable<Segment> RowSegments(int y, ColorSystem? colorSystem)
    {
        if (y >= _rows.Count)
        {
            yield break;
        }

        var row = _rows[y];
        var end = row.Length;
        while (end > 0 && IsBlank(row[end - 1]))
        {
            end--;
        }

        var text = new StringBuilder();
        Cell? run = null;
        for (var c = 0; c < end; c++)
        {
            var cell = row[c] ?? Cell.Blank;
            if (cell.Width == 0)
            {
                continue; // the right half of a wide character
            }

            if (run is not null && !SameStyle(run, cell))
            {
                yield return new Segment(text.ToString(), StyleOf(run, colorSystem));
                text.Clear();
            }

            run = cell;
            text.Append(cell.Text);
        }

        if (run is not null)
        {
            yield return new Segment(text.ToString(), StyleOf(run, colorSystem));
        }
    }

    private static Style StyleOf(Cell cell, ColorSystem? colorSystem)
        => new(
            foreground: cell.Foreground is { } f ? SpectreColorMap.ToSpectre(f, colorSystem) : null,
            background: cell.Background is { } b ? SpectreColorMap.ToSpectre(b, colorSystem) : null,
            decoration: cell.Decoration);

    private static bool SameStyle(Cell a, Cell b)
        => Nullable.Equals(a.Foreground, b.Foreground) && Nullable.Equals(a.Background, b.Background) && a.Decoration == b.Decoration;

    private static bool IsBlank(Cell? cell)
        => cell is null || (cell.Text == " " && cell.Background is null && cell.Decoration == Decoration.None);

    private static bool Contains(Rect box, int x, int y)
        => x >= box.X && x < box.Right && y >= box.Y && y < box.Bottom;

    private bool Inside(int x, int y, Rect clip)
        => x >= 0 && y >= 0 && x < Width && x >= clip.X && x < clip.Right && y >= clip.Y && y - clip.Y < clip.Height;

    /// <summary>A combining mark or other zero-width scalar joins the character before it (its left half, when wide).</summary>
    private void JoinPrevious(int y, int column, int lineStart, Rect clip, System.Text.Rune rune)
    {
        var before = column - 1;
        if (before < Math.Max(lineStart, Math.Max(clip.X, 0)) || before >= Width || before >= clip.Right || y >= _rows.Count)
        {
            return;
        }

        var row = _rows[y];
        if (before > lineStart && row[before] is { Width: 0 })
        {
            before--;
        }

        if (row[before] is { } previous)
        {
            row[before] = previous with { Text = previous.Text + rune.ToString() };
        }
    }

    private Cell?[] RowAt(int y)
    {
        while (_rows.Count <= y)
        {
            _rows.Add(new Cell?[Width]);
        }

        return _rows[y];
    }

    private void Touch(int x) => UsedWidth = Math.Max(UsedWidth, x + 1);

    /// <summary>
    /// Before cell <paramref name="column"/> is overwritten, blank the other half of a wide character
    /// it is part of, so no row keeps half a character.
    /// </summary>
    private static void Unsplit(Cell?[] row, int column)
    {
        if (row[column] is not { } cell)
        {
            return;
        }

        if (cell.Width == 0 && column > 0 && row[column - 1] is { Width: 2 } head)
        {
            row[column - 1] = head with { Text = " ", Width = 1 };
        }
        else if (cell.Width == 2 && column + 1 < row.Length && row[column + 1] is { } tail)
        {
            row[column + 1] = tail with { Text = " ", Width = 1 };
        }
    }

    /// <summary>One cell: its text (a scalar plus any zero-width ones after it), width (0 = right half of a wide character) and resolved colors.</summary>
    private sealed record Cell(string Text, int Width, ColorValue? Foreground, ColorValue? Background, Decoration Decoration)
    {
        public static Cell Blank { get; } = new(" ", 1, null, null, Decoration.None);
    }
}
