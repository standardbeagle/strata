using Spectre.Console;
using Spectre.Console.Rendering;
using Strata.Core.Properties;
using Strata.Layout.Yoga;
using Strata.Properties.Styling;

namespace Strata.Render.Spectre;

/// <summary>
/// Projects a styled Strata tree into a Spectre.Console <see cref="IRenderable"/> for
/// inline (non-full-screen) console output.
/// </summary>
/// <remarks>
/// Walks the tree depth-first. Leaf nodes (no children) emit a styled text run built
/// from their <c>Underlying</c> object's string form. Container nodes emit their
/// children stacked vertically via a <see cref="Rows"/> renderable. Color, weight,
/// style, and decoration come from the cascade.
///
/// <para>When a <see cref="LayoutResult"/> is supplied (the Phase 4 overload
/// <see cref="Project(ITreeNode, ICascadeResult, LayoutResult)"/>), layout is honored:
/// a <c>display: grid</c> container emits a Spectre <see cref="Grid"/> sized to its
/// <c>grid-template-columns</c>, and a container holding absolutely-positioned children
/// emits a <see cref="Canvas"/>-free composition that places each child at its computed
/// rect origin via a <see cref="Layout"/>-style absolute layer (built with
/// <see cref="Grid"/> padding). The no-layout overload renders in document order.
/// <see cref="Project(ITreeNode, ICascadeResult, Strata.Layout.Yoga.Size)"/> computes the layout itself
/// (<see cref="ComputeLayout"/>), measuring each leaf by the text this projection draws
/// (<see cref="DrawnText"/>).</para>
///
/// <para>The projection is pure: given the same inputs it produces an equivalent renderable,
/// with no side effects.</para>
/// </remarks>
public sealed class SpectreProjection : IProjection<IRenderable>
{
    /// <summary>
    /// Optional hook to turn a node's underlying object into display text. Defaults to
    /// <see cref="object.ToString"/> on <see cref="ITreeNode.Underlying"/>.
    /// </summary>
    public Func<ITreeNode, string> TextSelector { get; init; } = DefaultText;

    /// <summary>
    /// The color system the output is for, or <see langword="null"/> (the default) to emit
    /// 24-bit colors and let Spectre downgrade them. Set it to the console's
    /// <c>Profile.Capabilities.ColorSystem</c> on a 16- or 8-color terminal: Strata then picks
    /// the palette entry itself and keeps hue, where Spectre's RGB-distance downgrade turns most
    /// pastel colors grey (<c>#88ccff</c> → silver).
    /// </summary>
    public ColorSystem? ColorSystem { get; init; }

    /// <summary>
    /// When <see langword="true"/> (the default), C0/C1 control characters in node text and in
    /// dialog titles (ESC, BEL, CSI, CR, …) are replaced by visible stand-ins (U+2400 control
    /// pictures, or U+FFFD for C1) instead of being written raw, so data such as a file name or
    /// process title cannot retitle, clear or otherwise drive the terminal. The bidirectional
    /// embedding, override and isolate controls (U+202A–U+202E, U+2066–U+2069), which reorder
    /// how the following text displays ("Trojan Source"), and unpaired surrogates become U+FFFD
    /// too. Newline is kept; tab is expanded to spaces either way.
    /// </summary>
    public bool EscapeControlCharacters { get; init; } = true;

    /// <inheritdoc/>
    public IRenderable Project(ITreeNode root, ICascadeResult cascade)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(cascade);
        return Render(root, cascade, layout: null);
    }

    /// <summary>
    /// Project the styled tree, honoring the computed <paramref name="layout"/>: grid containers
    /// render as Spectre grids and absolutely-positioned children are placed at their rects.
    /// A <see cref="LayoutResult.Trivial"/> layout falls back to document-order rendering.
    /// </summary>
    public IRenderable Project(ITreeNode root, ICascadeResult cascade, LayoutResult layout)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(cascade);
        ArgumentNullException.ThrowIfNull(layout);
        return Render(root, cascade, layout.Trivial ? null : layout);
    }

    /// <summary>
    /// Compute the layout this projection should draw with: <see cref="YogaLayoutPass"/> over
    /// <paramref name="available"/> cells, measuring each <c>auto</c>-sized leaf by
    /// <see cref="DrawnText"/>, so a box is as large as the text drawn in it. Prefer this to calling
    /// <see cref="YogaLayoutPass"/> yourself, which measures no text unless handed a selector.
    /// </summary>
    public LayoutResult ComputeLayout(ITreeNode root, ICascadeResult cascade, Strata.Layout.Yoga.Size available)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(cascade);
        return YogaLayoutPass.Compute(root, cascade, available, DrawnText);
    }

    /// <summary>
    /// Lay the tree out in <paramref name="available"/> cells with <see cref="ComputeLayout"/> and
    /// project it honoring that layout, as <see cref="Project(ITreeNode, ICascadeResult, LayoutResult)"/>
    /// does.
    /// </summary>
    public IRenderable Project(ITreeNode root, ICascadeResult cascade, Strata.Layout.Yoga.Size available)
        => Project(root, cascade, ComputeLayout(root, cascade, available));

    /// <summary>
    /// The text this projection draws for a leaf node, the way the layout pass should measure it:
    /// <see cref="TextSelector"/>'s text with tabs expanded, control characters replaced when
    /// <see cref="EscapeControlCharacters"/> is set, and a <c>Button</c>'s <c>[ … ]</c> chrome.
    /// A dialog's border and title are not included.
    /// </summary>
    public string DrawnText(ITreeNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        var text = LeafText(node);
        return IsButton(node) ? $"[ {text} ]" : text;
    }

    private string LeafText(ITreeNode node)
    {
        var text = ExpandTabs(TextSelector(node));
        return EscapeControlCharacters ? EscapeControls(text) : text;
    }

    private IRenderable Render(ITreeNode node, ICascadeResult cascade, LayoutResult? layout)
    {
        var content = RenderContent(node, cascade, layout);

        // A Dialog/Modal/Popup node floats its content inside a bordered, titled box — the static
        // equivalent of the Terminal.Gui Window the interactive projection raises for the same kind.
        if (IsDialog(node))
        {
            return WrapDialog(node, content);
        }

        return BorderOf(node, cascade) is { } border ? WrapBorder(node, cascade, content, border) : content;
    }

    /// <summary>
    /// The box border a <c>border-style</c> other than <c>none</c> draws, or <see langword="null"/>.
    /// Spectre has no dashed or dotted box, so those draw solid.
    /// </summary>
    private static BoxBorder? BorderOf(ITreeNode node, ICascadeResult cascade)
    {
        if (!cascade.TryGetComputed<EnumValue>(node, StylingProperties.BorderStyle, out var style))
        {
            return null;
        }

        return style.Value switch
        {
            "none" => null,
            "double" => BoxBorder.Double,
            "rounded" => BoxBorder.Rounded,
            "heavy" => BoxBorder.Heavy,
            "ascii" => BoxBorder.Ascii,
            _ => BoxBorder.Square,
        };
    }

    /// <summary>
    /// Draw a CSS border around <paramref name="content"/>: one cell on each side, as the layout
    /// pass reserves, with no padding of its own. An unset (<c>transparent</c>) <c>border-color</c>
    /// draws in the node's <c>color</c>, CSS's <c>currentcolor</c>.
    /// </summary>
    private Panel WrapBorder(ITreeNode node, ICascadeResult cascade, IRenderable content, BoxBorder border)
    {
        var color = cascade.TryGetComputed<ColorValue>(node, StylingProperties.BorderColor, out var borderColor)
            ? SpectreColorMap.ToSpectre(borderColor, ColorSystem)
            : null;
        color ??= SpectreColorMap.ToSpectre(cascade.GetComputed<ColorValue>(node, StylingProperties.Color), ColorSystem);
        return new Panel(content)
        {
            Border = border,
            BorderStyle = new Style(foreground: color),
            Padding = new Padding(0, 0, 0, 0),
        };
    }

    private IRenderable RenderContent(ITreeNode node, ICascadeResult cascade, LayoutResult? layout)
    {
        var children = node.Children.ToList();
        if (children.Count == 0)
        {
            return RenderLeaf(node, cascade);
        }

        if (layout is not null)
        {
            var display = Display(node, cascade);
            if (display == "grid")
            {
                return RenderGrid(node, children, cascade, layout);
            }

            if (children.Any(c => Position(c, cascade) == "absolute"))
            {
                return RenderAbsolute(children, cascade, layout);
            }
        }

        // A plain container stacks its children as rows, and rows of rows render exactly like one
        // flat list of rows. Flatten plain containers iteratively so tree depth never becomes
        // stack depth (here or inside Spectre's own recursive Rows rendering).
        var rendered = new List<IRenderable>();
        var pending = new Stack<IEnumerator<ITreeNode>>();
        pending.Push(children.GetEnumerator());
        try
        {
            while (pending.Count > 0)
            {
                var top = pending.Peek();
                if (!top.MoveNext())
                {
                    pending.Pop().Dispose();
                    continue;
                }

                var child = top.Current;
                if (IsPlainContainer(child, cascade, layout, out var grandchildren))
                {
                    pending.Push(grandchildren.GetEnumerator());
                }
                else
                {
                    rendered.Add(Render(child, cascade, layout));
                }
            }
        }
        finally
        {
            while (pending.Count > 0)
            {
                pending.Pop().Dispose();
            }
        }

        return new Rows(rendered);
    }

    /// <summary>
    /// True when <paramref name="node"/> would render as nothing but <see cref="Rows"/> of its
    /// children: it has children, is not a dialog, and (with a layout) is neither a grid nor a
    /// container of absolutely-positioned children.
    /// </summary>
    private static bool IsPlainContainer(ITreeNode node, ICascadeResult cascade, LayoutResult? layout, out List<ITreeNode> children)
    {
        children = node.Children.ToList();
        if (children.Count == 0 || IsDialog(node) || BorderOf(node, cascade) is not null)
        {
            return false;
        }

        if (layout is not null
            && (Display(node, cascade) == "grid" || children.Any(c => Position(c, cascade) == "absolute")))
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Render a <c>display: grid</c> container as a Spectre <see cref="Grid"/>. The column count
    /// comes from <c>grid-template-columns</c> (defaulting to a single column); children fill
    /// row-major, matching the layout pass's grid-as-flex emulation.
    /// </summary>
    private Grid RenderGrid(
        ITreeNode node,
        List<ITreeNode> children,
        ICascadeResult cascade,
        LayoutResult layout)
    {
        var columns = GridColumnCount(node, cascade);
        var tracks = cascade.GetComputed<TrackListValue>(node, LayoutProperties.GridTemplateColumns).Tracks;
        var gap = cascade.TryGetComputed<LengthValue>(node, LayoutProperties.ColumnGap, out var g) && g.Unit == LengthUnit.Cells
            ? Math.Max(0, (int)g.Value)
            : 0;
        var grid = new Grid();
        for (var c = 0; c < columns; c++)
        {
            // Per-column alignment from the column's first cell's text-align (children fill
            // row-major, so children[c] is the first cell in column c). Lets a stylesheet
            // right-align numeric columns: cells tagged text-align:right -> Justify.Right.
            // A fixed track (grid-template-columns: 24) sets the column's width, and column-gap
            // the space after every column but the last, as the layout pass sized them.
            var column = new GridColumn { Padding = new Padding(0, 0, c < columns - 1 ? gap : 0, 0) };
            if (!tracks.IsDefaultOrEmpty && tracks[c].Unit == LengthUnit.Cells && tracks[c].Value >= 1)
            {
                column.Width = (int)tracks[c].Value;
            }

            if (c < children.Count)
            {
                column.Alignment = cascade.GetComputed<EnumValue>(children[c], StylingProperties.TextAlign).Value switch
                {
                    "right" => Justify.Right,
                    "center" => Justify.Center,
                    _ => Justify.Left,
                };
            }

            grid.AddColumn(column);
        }

        for (var i = 0; i < children.Count; i += columns)
        {
            var rowCells = new IRenderable[Math.Min(columns, children.Count - i)];
            for (var c = 0; c < rowCells.Length; c++)
            {
                rowCells[c] = Render(children[i + c], cascade, layout);
            }

            grid.AddRow(rowCells);
        }

        return grid;
    }

    /// <summary>
    /// Render a container with absolutely-positioned children onto a <see cref="Canvas"/>-style
    /// layer: in-flow children stack as rows, and each absolute child is overlaid at its computed
    /// rect using leading blank lines and left padding so the annotation lands at (X, Y).
    /// </summary>
    private Rows RenderAbsolute(
        List<ITreeNode> children,
        ICascadeResult cascade,
        LayoutResult layout)
    {
        var layers = new List<IRenderable>();

        var flow = children.Where(c => Position(c, cascade) != "absolute").ToList();
        if (flow.Count > 0)
        {
            layers.Add(new Rows(flow.Select(c => Render(c, cascade, layout))));
        }

        // Absolutely-positioned children compose on top in ascending z-index order: a higher
        // z-index paints later, so its layer lands last and reads as the frontmost overlay.
        // OrderBy is stable, so equal z-indexes keep document order — the prior behavior.
        var absolute = children
            .Where(c => Position(c, cascade) == "absolute")
            .OrderBy(c => ZIndex(c, cascade));

        foreach (var child in absolute)
        {
            var rect = layout.GetRect(child);
            var inner = Render(child, cascade, layout);
            var placed = new Padder(inner).PadLeft(Math.Max(0, rect.X)).PadTop(Math.Max(0, rect.Y));
            layers.Add(placed);
        }

        return new Rows(layers);
    }

    private Text RenderLeaf(ITreeNode node, ICascadeResult cascade)
    {
        var text = LeafText(node);
        var style = BuildStyle(node, cascade);

        // A Button leaf wears bracket chrome — the conventional terminal button affordance —
        // so it reads as an actionable control rather than a bare label. Its :focused style
        // (e.g. an inverted color rule) still applies through BuildStyle.
        if (IsButton(node))
        {
            return new Text($"[ {text} ]", style);
        }

        return new Text(text, style);
    }

    /// <summary>Wrap dialog content in a bordered, titled panel — a floating dialog box.</summary>
    private Panel WrapDialog(ITreeNode node, IRenderable content)
    {
        // The title is data (a Title attribute), but PanelHeader parses its text as Spectre markup:
        // escape it so "[red]" or a stray '[' is shown, not interpreted or thrown on.
        var title = ExpandTabs(DialogTitle(node));
        if (EscapeControlCharacters)
        {
            title = EscapeControls(title);
        }

        var panel = new Panel(content)
        {
            Border = BoxBorder.Rounded,
            Header = new PanelHeader(Markup.Escape(title)),
        };
        return panel;
    }

    private static string DialogTitle(ITreeNode node)
        => node.TryGetAttribute("Title", out var title) && title is not null
            ? title.ToString() ?? node.Kind
            : node.Kind;

    private static bool IsButton(ITreeNode node)
        => string.Equals(node.Kind, "Button", StringComparison.OrdinalIgnoreCase);

    private static bool IsDialog(ITreeNode node)
        => string.Equals(node.Kind, "Dialog", StringComparison.OrdinalIgnoreCase)
            || string.Equals(node.Kind, "Modal", StringComparison.OrdinalIgnoreCase)
            || string.Equals(node.Kind, "Popup", StringComparison.OrdinalIgnoreCase);

    private static double ZIndex(ITreeNode node, ICascadeResult cascade)
        => cascade.TryGetComputed<NumberValue>(node, LayoutProperties.ZIndex, out var z) ? z.Value : 0d;

    /// <summary>
    /// Replace control characters (other than tab and newline), bidirectional embedding/override/
    /// isolate controls and unpaired surrogates with visible stand-ins.
    /// </summary>
    internal static string EscapeControls(string text)
    {
        var i = 0;
        while (i < text.Length && !IsEscapable(text, i))
        {
            i++;
        }

        if (i == text.Length)
        {
            return text;
        }

        var sb = new System.Text.StringBuilder(text.Length);
        sb.Append(text, 0, i);
        for (; i < text.Length; i++)
        {
            var c = text[i];
            if (!IsEscapable(text, i))
            {
                sb.Append(c);
            }
            else if (c < 0x20)
            {
                sb.Append((char)(0x2400 + c)); // ␛ ␇ ␍ …
            }
            else if (c == 0x7F)
            {
                sb.Append('\u2421'); // ␡
            }
            else
            {
                // C1 (0x80–0x9F, e.g. the 8-bit CSI 0x9B), a bidi control, or a lone surrogate.
                sb.Append('\uFFFD');
            }
        }

        return sb.ToString();
    }

    private static bool IsEscapable(string text, int index)
    {
        var c = text[index];
        if ((c < 0x20 && c != '\t' && c != '\n') || (c >= 0x7F && c <= 0x9F))
        {
            return true;
        }

        // Bidi embeddings/overrides (LRE RLE PDF LRO RLO) and isolates (LRI RLI FSI PDI): they
        // reorder the display of whatever follows, so data could make "exe.txt" read as "txt.exe".
        if (c is (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069'))
        {
            return true;
        }

        if (char.IsHighSurrogate(c))
        {
            return index + 1 >= text.Length || !char.IsLowSurrogate(text[index + 1]);
        }

        return char.IsLowSurrogate(c) && (index == 0 || !char.IsHighSurrogate(text[index - 1]));
    }

    /// <summary>
    /// Expand tabs to spaces at 8-cell tab stops measured from the start of each line. Spectre
    /// measures a tab as zero cells but the terminal jumps to its next tab stop, so a raw tab
    /// pushes the rest of the line (and any border or column after it) out of alignment. The
    /// layout pass measures text with the same <see cref="CellText"/> rules, so a measured box
    /// fits the expanded text.
    /// </summary>
    internal static string ExpandTabs(string text) => CellText.ExpandTabs(text);

    private Style BuildStyle(ITreeNode node, ICascadeResult cascade)
    {
        var color = cascade.GetComputed<ColorValue>(node, StylingProperties.Color);
        var background = cascade.GetComputed<ColorValue>(node, StylingProperties.Background);
        var weight = cascade.GetComputed<EnumValue>(node, StylingProperties.FontWeight);
        var fontStyle = cascade.GetComputed<EnumValue>(node, StylingProperties.FontStyle);
        var decoration = cascade.GetComputed<EnumValue>(node, StylingProperties.TextDecoration);

        var decorations = Decoration.None;
        if (string.Equals(weight.Value, "bold", StringComparison.OrdinalIgnoreCase))
        {
            decorations |= Decoration.Bold;
        }

        if (string.Equals(fontStyle.Value, "italic", StringComparison.OrdinalIgnoreCase))
        {
            decorations |= Decoration.Italic;
        }

        decorations |= decoration.Value switch
        {
            "underline" => Decoration.Underline,
            "strikethrough" => Decoration.Strikethrough,
            _ => Decoration.None,
        };

        return new Style(
            foreground: SpectreColorMap.ToSpectre(color, ColorSystem),
            background: SpectreColorMap.ToSpectre(background, ColorSystem),
            decoration: decorations);
    }

    private static string Display(ITreeNode node, ICascadeResult cascade)
        => cascade.GetComputed<EnumValue>(node, LayoutProperties.Display).Value;

    private static string Position(ITreeNode node, ICascadeResult cascade)
        => cascade.GetComputed<EnumValue>(node, LayoutProperties.Position).Value;

    private static int GridColumnCount(ITreeNode node, ICascadeResult cascade)
    {
        var tracks = cascade.GetComputed<TrackListValue>(node, LayoutProperties.GridTemplateColumns);
        return tracks.Tracks.IsDefaultOrEmpty ? 1 : tracks.Tracks.Length;
    }

    private static string DefaultText(ITreeNode node)
        => node.Underlying?.ToString() ?? node.Kind;
}
