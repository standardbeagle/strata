using System.Text;
using Spectre.Console;
using Spectre.Console.Rendering;
using Strata.Layout.Yoga;

namespace Strata.Render.Spectre;

/// <summary>
/// A grid of terminal cells that renderables are painted onto at cell offsets, in order: a layer
/// painted later covers the cells of earlier ones. The projection composes a container whose
/// children are absolutely positioned on one: the in-flow content first, then each absolute child
/// at its layout rect, so an overlay lands on top of the content at its position instead of on
/// lines of its own.
/// </summary>
/// <remarks>
/// <para>Each layer is rendered by Spectre at the width it is given and its segments are split into
/// cells by Unicode scalar, measured with <see cref="CellText.Width(Rune)"/> like the layout pass: a
/// wide character takes two cells, a zero-width one joins the cell before it. Painting over half of
/// a wide character blanks the other half, so a row never holds a broken character. Text reaches
/// the canvas already sanitised (control and bidi characters replaced by the projection), and only
/// text segments are painted: a control-code segment is dropped, never copied into the grid.</para>
/// <para>Rows are written with the trailing cells that hold nothing (never painted, or a plain-style
/// space) trimmed. A row that holds nothing is an empty line.</para>
/// </remarks>
internal sealed class CellCanvas : Renderable
{
    private readonly List<Layer> _layers = new();

    /// <summary>The fewest rows the canvas renders, painted or not.</summary>
    public int MinHeight { get; init; }

    /// <summary>Blank rows kept below the lowest painted row.</summary>
    public int BottomMargin { get; init; }

    /// <summary>
    /// Paint <paramref name="renderable"/> with its top-left cell at (<paramref name="x"/>,
    /// <paramref name="y"/>), rendered at most <paramref name="width"/> cells wide (or as wide as the
    /// canvas leaves it). Negative offsets are clamped to 0.
    /// </summary>
    public void Paint(IRenderable renderable, int x, int y, int? width = null)
        => _layers.Add(new Layer(renderable, Math.Max(0, x), Math.Max(0, y), width is { } w ? Math.Max(0, w) : null));

    protected override Measurement Measure(RenderOptions options, int maxWidth)
    {
        var min = 0;
        var max = 0;
        foreach (var layer in _layers)
        {
            var available = LayerWidth(layer, maxWidth);
            if (available <= 0)
            {
                continue;
            }

            var measured = layer.Renderable.Measure(options, available);
            min = Math.Max(min, layer.X + Math.Min(measured.Min, available));
            max = Math.Max(max, layer.X + Math.Min(measured.Max, available));
        }

        return new Measurement(Math.Min(min, maxWidth), Math.Min(max, maxWidth));
    }

    protected override IEnumerable<Segment> Render(RenderOptions options, int maxWidth)
    {
        var width = Measure(options, maxWidth).Max;
        var rows = new List<Cell[]>();
        var bottom = 0;
        foreach (var layer in _layers)
        {
            var available = LayerWidth(layer, width);
            if (available <= 0)
            {
                continue;
            }

            var lines = Segment.SplitLines(layer.Renderable.Render(options, available), available);
            for (var i = 0; i < lines.Count; i++)
            {
                var row = RowAt(rows, layer.Y + i, width);
                PaintLine(row, lines[i], layer.X, layer.X + available);
            }

            bottom = Math.Max(bottom, layer.Y + lines.Count);
        }

        var height = Math.Max(MinHeight, bottom > 0 ? bottom + BottomMargin : 0);
        for (var y = 0; y < height; y++)
        {
            foreach (var segment in RowSegments(y < rows.Count ? rows[y] : null))
            {
                yield return segment;
            }

            yield return Segment.LineBreak;
        }
    }

    private static int LayerWidth(Layer layer, int canvasWidth)
    {
        var available = canvasWidth - layer.X;
        return layer.Width is { } w ? Math.Min(w, available) : available;
    }

    private static Cell[] RowAt(List<Cell[]> rows, int y, int width)
    {
        while (rows.Count <= y)
        {
            rows.Add(new Cell[width]);
        }

        return rows[y];
    }

    /// <summary>Paint one line's segments into <paramref name="row"/> from column <paramref name="x"/>, stopping at <paramref name="limit"/>.</summary>
    private static void PaintLine(Cell[] row, List<Segment> line, int x, int limit)
    {
        limit = Math.Min(limit, row.Length);
        var column = x;
        foreach (var segment in line)
        {
            if (segment.IsControlCode || segment.IsLineBreak)
            {
                continue;
            }

            foreach (var rune in segment.Text.EnumerateRunes())
            {
                var cells = CellText.Width(rune);
                if (cells == 0)
                {
                    // A combining mark or other zero-width scalar joins the character before it (the
                    // left half, when that character is wide).
                    var before = column - 1;
                    if (before > x && row[before] is { Width: 0 })
                    {
                        before--;
                    }

                    if (before >= x && row[before] is { } previous)
                    {
                        row[before] = previous with { Text = previous.Text + rune.ToString() };
                    }

                    continue;
                }

                if (column + cells > limit)
                {
                    return;
                }

                for (var c = column; c < column + cells; c++)
                {
                    Unsplit(row, c);
                }

                row[column] = new Cell(rune.ToString(), segment.Style, cells);
                if (cells == 2)
                {
                    row[column + 1] = new Cell(string.Empty, segment.Style, 0);
                }

                column += cells;
            }
        }
    }

    /// <summary>
    /// Before cell <paramref name="column"/> is overwritten, blank the other half of a wide character
    /// it is part of, so no row keeps half a character.
    /// </summary>
    private static void Unsplit(Cell[] row, int column)
    {
        if (row[column] is not { } cell)
        {
            return;
        }

        if (cell.Width == 0 && column > 0 && row[column - 1] is { Width: 2 } head)
        {
            row[column - 1] = new Cell(" ", head.Style, 1);
        }
        else if (cell.Width == 2 && column + 1 < row.Length && row[column + 1] is { } tail)
        {
            row[column + 1] = new Cell(" ", tail.Style, 1);
        }
    }

    private static IEnumerable<Segment> RowSegments(Cell[]? row)
    {
        if (row is null)
        {
            yield break;
        }

        var end = row.Length;
        while (end > 0 && IsBlank(row[end - 1]))
        {
            end--;
        }

        var text = new StringBuilder();
        Style? style = null;
        for (var c = 0; c < end; c++)
        {
            var cell = row[c] ?? Cell.Blank;
            if (cell.Width == 0)
            {
                continue; // the right half of a wide character
            }

            if (style is not null && !style.Value.Equals(cell.Style))
            {
                yield return new Segment(text.ToString(), style.Value);
                text.Clear();
            }

            style = cell.Style;
            text.Append(cell.Text);
        }

        if (style is not null)
        {
            yield return new Segment(text.ToString(), style.Value);
        }
    }

    private static bool IsBlank(Cell? cell)
        => cell is null || (cell.Text == " " && cell.Style.Equals(Style.Plain));

    private sealed record Layer(IRenderable Renderable, int X, int Y, int? Width);

    /// <summary>One cell: its text (a scalar plus any zero-width ones after it), style and width (0 = right half of a wide character).</summary>
    private sealed record Cell(string Text, Style Style, int Width)
    {
        public static Cell Blank { get; } = new(" ", Style.Plain, 1);
    }
}
