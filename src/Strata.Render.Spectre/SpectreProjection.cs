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
/// <para>When a non-trivial <see cref="LayoutResult"/> is supplied (the overloads
/// <see cref="Project(ITreeNode, ICascadeResult, LayoutResult)"/> and
/// <see cref="Project(ITreeNode, ICascadeResult, Strata.Layout.Yoga.Size)"/>), the tree is drawn at the
/// rectangles the layout computed, on a grid of cells: <c>display: flex</c> rows side by side, padding,
/// margins, <c>width</c>/<c>height</c>, grids and <c>position: absolute</c> boxes where the layout put
/// them, a <c>display: none</c> subtree not at all, and <c>overflow: hidden</c>/<c>ellipsis</c> clipping
/// to the box. Absolute children paint over the in-flow content in ascending <c>z-index</c>. A dialog
/// is drawn the size of its box. The no-layout overload renders in document order.
/// <see cref="Project(ITreeNode, ICascadeResult, Strata.Layout.Yoga.Size)"/> computes the layout itself
/// (<see cref="ComputeLayout"/>), measuring each leaf by the text this projection draws
/// (<see cref="DrawnText"/>).</para>
///
/// <para>A partially transparent color is blended with the color behind it: with a layout, the
/// background already painted in the cell (an ancestor's or an earlier sibling's); without one, a
/// text color with the node's own background. Where nothing opaque is behind it, it blends with
/// <see cref="TerminalBackground"/> when that is set, and otherwise draws opaque at 50% alpha or more
/// and not at all below (the terminal's own background is unknown).</para>
///
/// <para>The projection is pure: given the same inputs it produces an equivalent renderable,
/// with no side effects. Its settings are init-only, so one instance may project on several
/// threads at once, provided <see cref="TextSelector"/> is thread-safe and each tree is not
/// changed while it is projected.</para>
/// </remarks>
public sealed class SpectreProjection : IProjection<IRenderable>
{
    /// <summary>
    /// Optional hook to turn a node's underlying object into display text. Defaults to
    /// <see cref="object.ToString"/> on <see cref="ITreeNode.Underlying"/>, or the node's
    /// <see cref="ITreeNode.Kind"/> when it wraps nothing.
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

    /// <summary>
    /// The terminal's background color, if known, for blending partially transparent colors
    /// (<c>rgba(255, 0, 0, 0.5)</c>) that have nothing opaque behind them. <see langword="null"/>
    /// (the default): such a color draws opaque when its alpha is at least 0.5, and is left out
    /// (the terminal's default shows) when it is lower.
    /// </summary>
    public ColorValue? TerminalBackground { get; init; }

    /// <summary>
    /// Project the styled tree rooted at <paramref name="root"/> in document order, ignoring any
    /// layout properties.
    /// </summary>
    /// <param name="root">The tree's root.</param>
    /// <param name="cascade">The computed style for the tree.</param>
    /// <returns>A renderable for the whole tree.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="root"/> or <paramref name="cascade"/>
    /// is <see langword="null"/>.</exception>
    public IRenderable Project(ITreeNode root, ICascadeResult cascade)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(cascade);
        return Render(root, cascade);
    }

    /// <summary>
    /// Project the styled tree, drawing every node at the rectangle the computed
    /// <paramref name="layout"/> gave it (see the class remarks). A
    /// <see cref="LayoutResult.Trivial"/> layout falls back to document-order rendering.
    /// </summary>
    /// <param name="root">The tree's root.</param>
    /// <param name="cascade">The computed style for the tree.</param>
    /// <param name="layout">The layout of the same tree, preferably from <see cref="ComputeLayout"/>
    /// (a layout from <see cref="YogaLayoutPass"/> directly has no room for dialog frames).</param>
    /// <returns>A renderable for the whole tree.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public IRenderable Project(ITreeNode root, ICascadeResult cascade, LayoutResult layout)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(cascade);
        ArgumentNullException.ThrowIfNull(layout);
        return layout.Trivial ? Render(root, cascade) : new LayoutCanvas(this, root, cascade, layout);
    }

    /// <summary>
    /// Compute the layout this projection should draw with: <see cref="YogaLayoutPass"/> over
    /// <paramref name="available"/> cells, measuring each <c>auto</c>-sized leaf by
    /// <see cref="DrawnText"/>, so a box is as large as the text drawn in it. A dialog's box also
    /// holds the frame drawn around it: its rounded border and one blank cell inside it on every
    /// side (2 cells per edge, added to any declared <c>padding</c>; a CSS <c>border</c> on a dialog is
    /// that border cell, not another one), and it is at least as wide as
    /// its title needs (the title's width plus 4). Prefer this to calling
    /// <see cref="YogaLayoutPass"/> yourself, which measures no text and no frame.
    /// </summary>
    /// <remarks>
    /// The frame is layout the projection adds, not layout the stylesheet asked for: a tree whose
    /// stylesheet declares no layout property still gets <see cref="LayoutResult.TrivialResult"/>
    /// and renders in document order.
    /// </remarks>
    /// <param name="root">The tree's root.</param>
    /// <param name="cascade">The computed style for the tree.</param>
    /// <param name="available">The cells available to the root (e.g. the console width, with an
    /// unbounded height).</param>
    /// <returns>The layout, or <see cref="LayoutResult.TrivialResult"/> when no node declares a
    /// layout property.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="root"/> or <paramref name="cascade"/>
    /// is <see langword="null"/>.</exception>
    public LayoutResult ComputeLayout(ITreeNode root, ICascadeResult cascade, Strata.Layout.Yoga.Size available)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(cascade);
        var layout = YogaLayoutPass.Compute(root, cascade, available, DrawnText);
        if (layout.Trivial || !ContainsDialog(root))
        {
            return layout;
        }

        var framed = new DialogChromeCascade(cascade, IsDialog, DrawnTitleWidth);
        return YogaLayoutPass.Compute(root, framed, available, DrawnText);
    }

    /// <summary>
    /// Lay the tree out in <paramref name="available"/> cells with <see cref="ComputeLayout"/> and
    /// project it honoring that layout, as <see cref="Project(ITreeNode, ICascadeResult, LayoutResult)"/>
    /// does.
    /// </summary>
    /// <param name="root">The tree's root.</param>
    /// <param name="cascade">The computed style for the tree.</param>
    /// <param name="available">The cells available to the root.</param>
    /// <returns>A renderable for the whole tree.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="root"/> or <paramref name="cascade"/>
    /// is <see langword="null"/>.</exception>
    public IRenderable Project(ITreeNode root, ICascadeResult cascade, Strata.Layout.Yoga.Size available)
        => Project(root, cascade, ComputeLayout(root, cascade, available));

    /// <summary>
    /// The text this projection draws for a leaf node, the way the layout pass should measure it:
    /// <see cref="TextSelector"/>'s text with tabs expanded, control characters replaced when
    /// <see cref="EscapeControlCharacters"/> is set, and a <c>Button</c>'s <c>[ … ]</c> chrome.
    /// A dialog's frame is not text: <see cref="ComputeLayout"/> reserves it around the dialog's box.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <returns>The text drawn for the node, possibly empty.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="node"/> is <see langword="null"/>.</exception>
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

    private IRenderable Render(ITreeNode node, ICascadeResult cascade)
    {
        var content = RenderContent(node, cascade);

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
    internal static BoxBorder? BorderOf(ITreeNode node, ICascadeResult cascade)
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
        var value = cascade.TryGetComputed<ColorValue>(node, StylingProperties.BorderColor, out var borderColor) && borderColor.A != 0
            ? borderColor
            : cascade.GetComputed<ColorValue>(node, StylingProperties.Color);
        var color = ColorBlend.Over(value, backdrop: null, TerminalBackground) is { } c ? SpectreColorMap.ToSpectre(c, ColorSystem) : null;
        return new Panel(content)
        {
            Border = border,
            BorderStyle = new Style(foreground: color),
            Padding = new Padding(0, 0, 0, 0),
        };
    }

    private IRenderable RenderContent(ITreeNode node, ICascadeResult cascade)
    {
        var children = node.Children.Where(c => !IsHidden(c, cascade)).ToList();
        if (children.Count == 0)
        {
            return node.Children.Any() ? new Rows() : RenderLeaf(node, cascade);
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
                if (IsHidden(child, cascade))
                {
                    continue;
                }

                if (IsPlainContainer(child, cascade, out var grandchildren))
                {
                    pending.Push(grandchildren.GetEnumerator());
                }
                else
                {
                    rendered.Add(Render(child, cascade));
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
    /// children: it has children and is neither a dialog nor bordered.
    /// </summary>
    private static bool IsPlainContainer(ITreeNode node, ICascadeResult cascade, out List<ITreeNode> children)
    {
        children = node.Children.ToList();
        return children.Count > 0 && !IsDialog(node) && BorderOf(node, cascade) is null;
    }

    /// <summary><c>display: none</c>: the node and its subtree are not drawn.</summary>
    private static bool IsHidden(ITreeNode node, ICascadeResult cascade)
        => cascade.TryGetComputed<EnumValue>(node, LayoutProperties.Display, out var display) && display.Value == "none";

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

    /// <summary>
    /// Wrap dialog content in a bordered, titled panel — a floating dialog box.
    /// </summary>
    private Panel WrapDialog(ITreeNode node, IRenderable content)
    {
        // The title is data (a Title attribute), but PanelHeader parses its text as Spectre markup:
        // escape it so "[red]" or a stray '[' is shown, not interpreted or thrown on.
        var panel = new Panel(content)
        {
            Border = BoxBorder.Rounded,
            Header = new PanelHeader(Markup.Escape(DrawnTitle(node))),
        };
        return panel;
    }

    /// <summary>A dialog's title as drawn: tabs expanded and, when escaping, control characters replaced.</summary>
    internal string DrawnTitle(ITreeNode node)
    {
        var title = ExpandTabs(DialogTitle(node));
        return EscapeControlCharacters ? EscapeControls(title) : title;
    }

    /// <summary>The cells the drawn title takes in the panel's top border (Spectre draws it on one line, trimmed).</summary>
    private int DrawnTitleWidth(ITreeNode node)
        => CellText.Width(DrawnTitle(node).Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\n', ' ').Trim());

    private static bool ContainsDialog(ITreeNode root)
    {
        var pending = new Stack<ITreeNode>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (IsDialog(node))
            {
                return true;
            }

            foreach (var child in node.Children)
            {
                pending.Push(child);
            }
        }

        return false;
    }

    private static string DialogTitle(ITreeNode node)
        => node.TryGetAttribute("Title", out var title) && title is not null
            ? title.ToString() ?? node.Kind
            : node.Kind;

    private static bool IsButton(ITreeNode node)
        => string.Equals(node.Kind, "Button", StringComparison.OrdinalIgnoreCase);

    internal static bool IsDialog(ITreeNode node)
        => string.Equals(node.Kind, "Dialog", StringComparison.OrdinalIgnoreCase)
            || string.Equals(node.Kind, "Modal", StringComparison.OrdinalIgnoreCase)
            || string.Equals(node.Kind, "Popup", StringComparison.OrdinalIgnoreCase);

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

        // Without a layout nothing is painted behind a node but its own background: a partially
        // transparent background blends with the terminal's, and the text color with the result.
        var back = ColorBlend.Over(background, backdrop: null, TerminalBackground);
        var fore = ColorBlend.Over(color, back, TerminalBackground);
        return new Style(
            foreground: fore is { } f ? SpectreColorMap.ToSpectre(f, ColorSystem) : null,
            background: back is { } b ? SpectreColorMap.ToSpectre(b, ColorSystem) : null,
            decoration: decorations);
    }

    private static string DefaultText(ITreeNode node)
        => node.Underlying?.ToString() ?? node.Kind;
}
