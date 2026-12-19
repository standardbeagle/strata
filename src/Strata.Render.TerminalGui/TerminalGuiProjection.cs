using System.Collections.ObjectModel;
using System.Text;
using Strata.Core.Properties;
using Strata.Interaction;
using Strata.Properties.Styling;
using Terminal.Gui.Drawing;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;
using TgAttribute = Terminal.Gui.Drawing.Attribute;
using TgColor = Terminal.Gui.Drawing.Color;
using System.Diagnostics.CodeAnalysis;

namespace Strata.Render.TerminalGui;

/// <summary>
/// Projects a styled Strata tree into a Terminal.Gui v2 <see cref="View"/> tree for full-screen
/// output, sharing the cascade engine with <c>SpectreProjection</c>.
/// </summary>
/// <remarks>
/// <para>
/// Unlike the Spectre projection — which is stateless and rebuilds an <c>IRenderable</c> on every
/// call — Terminal.Gui <see cref="View"/>s are stateful objects that own focus, layout, and a
/// driver-side display cache. Recreating them on every cascade would discard focus and flicker.
/// This projection therefore <em>reconciles</em>: it keeps a <c>node → View</c> map and, on each
/// <see cref="Project"/>, updates the existing view tree in place (the React-style diff described
/// in <c>docs/03-tech-design.md</c> §5.2).
/// </para>
/// <list type="bullet">
///   <item>A node seen for the first time gets a freshly created view, attached to its parent.</item>
///   <item>A node seen before keeps its view; only its mutable properties (text, colors) are
///         refreshed. The view instance — and thus its focus and layout state — is preserved
///         across cascades.</item>
///   <item>A node that disappeared from the tree has its view removed from its parent and disposed,
///         and is dropped from the map.</item>
/// </list>
/// <para>
/// Reconciliation rests on <see cref="ITreeNode"/> identity being stable across cascade runs
/// (reinforcing the Phase 0 design): the same logical node must compare equal between cascades for
/// its view — and the focus living on it — to survive. When that holds, focus and selection state
/// persist across re-cascade with no extra bookkeeping.
/// </para>
/// <para>
/// <b>Fallback not taken.</b> The plan's mid-phase checkpoint allowed a tear-down-and-recreate
/// fallback if diff reconciliation proved intractable. It did not: Terminal.Gui's
/// <see cref="View"/> exposes mutable <see cref="View.Text"/>, <see cref="View.SetScheme"/>, and
/// a <see cref="View.SubViews"/> collection with add/remove, so in-place update is
/// straightforward. The diff path is the one shipped.
/// </para>
/// <para>
/// Not thread-safe, and it creates and changes Terminal.Gui views: call <see cref="Project"/>,
/// <see cref="TryGetView"/> and <see cref="Dispose"/> on the Terminal.Gui application's thread
/// (from another thread, marshal through the application's <c>Invoke</c>).
/// </para>
/// </remarks>
public sealed class TerminalGuiProjection : IProjection<View>, IDisposable
{
    // The reconciliation map: one persistent View per logical node, keyed by node identity.
    private readonly Dictionary<ITreeNode, View> _viewByNode = new();

    // What each view was built as. A node whose shape changes (a leaf gains children, its kind
    // becomes Button, …) needs a different View type, so its view is rebuilt.
    private readonly Dictionary<ITreeNode, ViewShape> _shapeByNode = new();

    // The text last projected into each TextField. A field is the user's to edit, so a re-project
    // writes the node's text into it only when that text changed (a store update), never just
    // because something else re-rendered, which would throw away what the user typed.
    private readonly Dictionary<ITreeNode, string> _fieldTextByNode = new();

    // Terminal.Gui reads '_' in Text and Title as a hotkey marker and hides it ("snake_case" draws
    // as "snakecase"). Projected text is data, so the projection turns the marker off.
    private static readonly Rune NoHotKey = new(0xFFFF);

    private bool _disposed;

    /// <summary>
    /// Optional hook to turn a node's underlying object into display text. Defaults to
    /// <see cref="object.ToString"/> on <see cref="ITreeNode.Underlying"/>, or the node's
    /// <see cref="ITreeNode.Kind"/> when it wraps nothing.
    /// </summary>
    public Func<ITreeNode, string> TextSelector { get; init; } = DefaultText;

    /// <summary>
    /// Decides which nodes' views take Terminal.Gui focus (Tab order, keyboard input). By default
    /// only interactive kinds do: <c>Button</c>, <c>TextField</c>, <c>List</c> and dialogs. Static
    /// text does not, so Tab moves between controls and the first control, not a heading, starts
    /// focused. A host whose plain rows should take focus (to <see cref="View.SetFocus()"/> the
    /// <see cref="FocusController"/>'s node) returns <see langword="true"/> for them here.
    /// </summary>
    public Func<ITreeNode, bool>? Focusable { get; init; }

    /// <summary>The number of nodes currently backed by a live view.</summary>
    public int LiveViewCount => _viewByNode.Count;

    /// <summary>
    /// Look up the live view backing <paramref name="node"/>, if the node has been projected. A host
    /// uses this to drive Terminal.Gui focus onto the node its <c>FocusController</c> just focused.
    /// </summary>
    /// <param name="node">The node.</param>
    /// <param name="view">The node's live view, or <see langword="null"/> when it has none.</param>
    /// <returns><see langword="true"/> if the node was in the tree at the last <see cref="Project"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="node"/> is <see langword="null"/>.</exception>
    public bool TryGetView(ITreeNode node, [NotNullWhen(true)] out View? view)
    {
        ArgumentNullException.ThrowIfNull(node);
        return _viewByNode.TryGetValue(node, out view);
    }

    /// <summary>
    /// Project (or re-project) the styled tree rooted at <paramref name="root"/> into a Terminal.Gui
    /// view, reconciling against the views produced by any prior call. The returned view is the
    /// root's view; mount it once into the running Terminal.Gui top-level view and call
    /// <see cref="Project"/> again after each re-cascade to refresh it in place.
    /// </summary>
    /// <param name="root">The tree's root.</param>
    /// <param name="cascade">The computed style for the tree.</param>
    /// <returns>The root's view: for the same root node, the same instance as the previous call's
    /// unless the root changed shape (e.g. a leaf gained children), in which case the old view was
    /// removed from its parent and disposed.</returns>
    /// <exception cref="ObjectDisposedException">The projection has been disposed.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="root"/> or <paramref name="cascade"/>
    /// is <see langword="null"/>.</exception>
    public View Project(ITreeNode root, ICascadeResult cascade)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(cascade);

        var live = new HashSet<ITreeNode>();
        var view = Reconcile(root, cascade, parent: null, live);
        PruneRemoved(live);
        return view;
    }

    private View Reconcile(ITreeNode node, ICascadeResult cascade, View? parent, HashSet<ITreeNode> live)
    {
        live.Add(node);

        var shape = ShapeOf(node);
        if (_viewByNode.TryGetValue(node, out var view) && _shapeByNode[node] != shape)
        {
            // Same node, different kind of view: rebuild it. Its subviews belong to child nodes
            // that reconcile below, so detach them first (disposing a View disposes its subviews).
            foreach (var sub in view.SubViews.ToList())
            {
                view.Remove(sub);
            }

            view.SuperView?.Remove(view);
            view.Dispose();
            _viewByNode.Remove(node);
            _fieldTextByNode.Remove(node);
            view = null;
        }

        if (view is null)
        {
            view = CreateView(node, cascade, shape);
            _viewByNode[node] = view;
            _shapeByNode[node] = shape;
            parent?.Add(view);
        }
        else
        {
            UpdateView(view, node, cascade);
            if (parent is not null && !ReferenceEquals(view.SuperView, parent))
            {
                // The node moved to a different parent: move its view with it.
                view.SuperView?.Remove(view);
                parent.Add(view);
            }
        }

        ReconcileChildren(view, node, cascade, live);
        return view;
    }

    private View CreateView(ITreeNode node, ICascadeResult cascade, ViewShape shape)
    {
        View view;
        if (shape == ViewShape.Button)
        {
            // Native button widget: Terminal.Gui's Button renders [ Text ] chrome, takes focus, and
            // raises Accept on Enter/Space. Command activation flows through the CSS command bindings
            // the interaction host subscribes on the focused node — the same path other controls use.
            view = new Button { HotKeySpecifier = NoHotKey, Text = TextSelector(node) };
            view.Width = Dim.Auto();
            view.Height = Dim.Auto();
        }
        else if (shape == ViewShape.Dialog)
        {
            // Native popup/modal/dialog: a bordered, titled Window floating centered above the rest
            // of the tree. ReconcileChildren centers and sizes it; ApplyZOrder keeps it frontmost.
            // (Terminal.Gui 2.x makes a Window modal only when it is run, not when it is a subview.)
            view = new Window { HotKeySpecifier = NoHotKey, Title = DialogTitle(node) };
            view.Width = Dim.Absolute(DefaultDialogWidth);
            view.Height = Dim.Absolute(DefaultDialogHeight);
        }
        else if (shape == ViewShape.TextField)
        {
            var text = TextSelector(node);
            var field = new TextField { Text = text };
            _fieldTextByNode[node] = text;
            field.Width = Dim.Fill();
            field.Height = Dim.Absolute(1);
            view = field;
        }
        else if (shape == ViewShape.List)
        {
            var list = new ListView();
            list.SetSource(new ObservableCollection<string>(Items(node)));
            list.Width = Dim.Fill();
            list.Height = Dim.Fill();
            view = list;
        }
        else
        {
            var isLeaf = shape == ViewShape.Leaf;
            view = isLeaf ? new Label { HotKeySpecifier = NoHotKey, Text = TextSelector(node) } : new View();
            view.Width = Dim.Fill();
            view.Height = isLeaf ? Dim.Auto() : Dim.Fill();
        }

        view.X = 0;
        view.Y = 0;
        view.SetScheme(BuildScheme(node, cascade));
        ApplyBorder(view, node, cascade);

        // Interactive controls take focus; plain containers route it to their children. Static
        // text takes it only when the host's Focusable predicate says so.
        view.CanFocus = Focusable?.Invoke(node) ?? shape is ViewShape.Button or ViewShape.Dialog or ViewShape.TextField or ViewShape.List;
        return view;
    }

    private void UpdateView(View view, ITreeNode node, ICascadeResult cascade)
    {
        // Only mutable, cascade-derived state is refreshed; the view instance (and its focus) stays.
        switch (view)
        {
            case Button button:
                SetText(button, TextSelector(node));
                break;
            case Window window when IsDialog(node):
                var title = DialogTitle(node);
                if (!string.Equals(window.Title?.ToString(), title, StringComparison.Ordinal))
                {
                    window.Title = title;
                }

                break;
            case Label label:
                SetText(label, TextSelector(node));
                break;
            case TextField field:
                var fieldText = TextSelector(node);
                if (!_fieldTextByNode.TryGetValue(node, out var projected) || !string.Equals(projected, fieldText, StringComparison.Ordinal))
                {
                    _fieldTextByNode[node] = fieldText;

                    // TextField.Text hides View.Text; the base property is not what the field shows.
                    if (!string.Equals(field.Text, fieldText, StringComparison.Ordinal))
                    {
                        field.Text = fieldText;
                    }
                }

                break;
            case ListView listView:
                listView.SetSource(new ObservableCollection<string>(Items(node)));
                break;
        }

        view.SetScheme(BuildScheme(node, cascade));
        ApplyBorder(view, node, cascade);
    }

    /// <summary>
    /// Draw a CSS <c>border</c> as the view's Border adornment: one cell on every side in the
    /// <c>border-style</c>'s line style, in <c>border-color</c> (the node's <c>color</c> when unset).
    /// A dialog keeps its window frame. Terminal.Gui has no ASCII line style, so <c>ascii</c> draws
    /// single lines.
    /// </summary>
    private static void ApplyBorder(View view, ITreeNode node, ICascadeResult cascade)
    {
        if (IsDialog(node))
        {
            return;
        }

        var style = BorderLineStyle(node, cascade);
        if (view.BorderStyle != style)
        {
            view.BorderStyle = style;
        }

        if (style == LineStyle.None || view.Border?.View is not View borderView)
        {
            return;
        }

        var color = cascade.TryGetComputed<ColorValue>(node, StylingProperties.BorderColor, out var c) && c.A != 0
            ? c
            : cascade.GetComputed<ColorValue>(node, StylingProperties.Color);
        var back = ResolvedBackground(node, cascade);
        var foreground = TerminalGuiColorMap.ToTerminalGui(color, back, new TgColor(ColorName16.Gray));
        var normal = new TgAttribute(foreground, TerminalGuiColorMap.ToTerminalGui(back));
        borderView.SetScheme(new Scheme(normal) { Focus = normal, HotNormal = normal, HotFocus = normal, Disabled = normal });
    }

    /// <summary>The line style a node's <c>border-style</c> draws, <see cref="LineStyle.None"/> for none.</summary>
    internal static LineStyle BorderLineStyle(ITreeNode node, ICascadeResult cascade)
    {
        if (!cascade.TryGetComputed<EnumValue>(node, StylingProperties.BorderStyle, out var style))
        {
            return LineStyle.None;
        }

        return style.Value switch
        {
            "none" => LineStyle.None,
            "double" => LineStyle.Double,
            "dashed" => LineStyle.Dashed,
            "dotted" => LineStyle.Dotted,
            "rounded" => LineStyle.Rounded,
            "heavy" => LineStyle.Heavy,
            _ => LineStyle.Single,
        };
    }

    private void ReconcileChildren(View view, ITreeNode node, ICascadeResult cascade, HashSet<ITreeNode> live)
    {
        var children = node.Children.ToList();
        View? previousInFlow = null;
        var ordered = new List<(View View, double Z)>(children.Count);

        foreach (var child in children)
        {
            var childView = Reconcile(child, cascade, view, live);
            ApplyChildLayout(childView, child, cascade, ref previousInFlow);
            ordered.Add((childView, ZIndex(child, cascade)));
        }

        ApplyZOrder(view, ordered);
    }

    /// <summary>
    /// Position one child within its parent. Dialogs float centered, <c>position: absolute</c>
    /// children sit at their <c>top</c>/<c>left</c> insets, and static children stack vertically
    /// beneath the previous in-flow sibling (the default vertical-stack behavior).
    /// </summary>
    private static void ApplyChildLayout(View childView, ITreeNode child, ICascadeResult cascade, ref View? previousInFlow)
    {
        if (IsDialog(child))
        {
            childView.X = Pos.Center();
            childView.Y = Pos.Center();
            ApplyExplicitSize(childView, child, cascade);
            return;
        }

        if (Position(child, cascade) == "absolute")
        {
            childView.X = Pos.Absolute(InsetCells(child, cascade, LayoutProperties.Left));
            childView.Y = Pos.Absolute(InsetCells(child, cascade, LayoutProperties.Top));
            ApplyExplicitSize(childView, child, cascade);
            return;
        }

        childView.X = 0;
        childView.Y = previousInFlow is null ? 0 : Pos.Bottom(previousInFlow);
        previousInFlow = childView;
    }

    /// <summary>
    /// Re-stack subviews by ascending z-index so the highest z-index paints frontmost. No-op when
    /// every child is at the default z — preserves creation order and avoids perturbing focus.
    /// </summary>
    private static void ApplyZOrder(View parent, List<(View View, double Z)> ordered)
    {
        if (ordered.All(o => o.Z == 0d))
        {
            return;
        }

        foreach (var (childView, _) in ordered.OrderBy(o => o.Z))
        {
            parent.MoveSubViewToEnd(childView);
        }
    }

    private static void ApplyExplicitSize(View view, ITreeNode node, ICascadeResult cascade)
    {
        if (cascade.TryGetComputed<LengthValue>(node, LayoutProperties.Width, out var w) && w.Unit == LengthUnit.Cells)
        {
            view.Width = Dim.Absolute((int)w.Value);
        }

        if (cascade.TryGetComputed<LengthValue>(node, LayoutProperties.Height, out var h) && h.Unit == LengthUnit.Cells)
        {
            view.Height = Dim.Absolute((int)h.Value);
        }
    }

    private static void SetText(View view, string text)
    {
        if (!string.Equals(view.Text, text, StringComparison.Ordinal))
        {
            view.Text = text;
        }
    }

    private void PruneRemoved(HashSet<ITreeNode> live)
    {
        if (_viewByNode.Count == live.Count)
        {
            return;
        }

        var removed = _viewByNode.Keys.Where(n => !live.Contains(n)).ToList();
        DetachThenDispose(removed.Select(n => _viewByNode[n]).ToList());
        foreach (var node in removed)
        {
            _viewByNode.Remove(node);
            _shapeByNode.Remove(node);
            _fieldTextByNode.Remove(node);
        }
    }

    /// <summary>
    /// Remove every view from its superview, then dispose them. Detaching all first means a removed
    /// parent no longer holds a removed child when it is disposed, so no view is disposed twice.
    /// </summary>
    private static void DetachThenDispose(List<View> views)
    {
        foreach (var view in views)
        {
            view.SuperView?.Remove(view);
        }

        foreach (var view in views)
        {
            view.Dispose();
        }
    }

    private static Scheme BuildScheme(ITreeNode node, ICascadeResult cascade)
    {
        var color = cascade.GetComputed<ColorValue>(node, StylingProperties.Color);
        var resolved = ResolvedBackground(node, cascade);

        var foreground = TerminalGuiColorMap.ToTerminalGui(color, resolved, new TgColor(ColorName16.Gray));
        var back = TerminalGuiColorMap.ToTerminalGui(resolved);

        var textStyle = TextStyleOf(node, cascade);
        var normal = new TgAttribute(foreground, back, textStyle);

        // A view Terminal.Gui focuses draws its text in the Focus attribute but clears the rest of
        // its row in Normal. When the node itself is :focused the cascade already styled it for
        // focus, so Focus = Normal and the whole row reads as one cursor. Otherwise (Terminal.Gui
        // focus the stylesheet does not know about, e.g. after Tab) Focus inverts Normal.
        var focus = node.PseudoStates.Contains(FocusController.FocusedState)
            ? normal
            : new TgAttribute(back, foreground, textStyle);
        return new Scheme(normal) { Focus = focus, HotNormal = normal, HotFocus = focus, Disabled = normal };
    }

    /// <summary>
    /// The background a node is drawn on: its own <c>background</c> over its ancestors', a
    /// partially transparent one blended with what is behind it, down to Terminal.Gui's default
    /// black when no ancestor sets one. A transparent background shows the ancestor's.
    /// </summary>
    internal static ColorValue ResolvedBackground(ITreeNode node, ICascadeResult cascade)
    {
        var chain = new Stack<ColorValue>();
        for (var n = node; n is not null; n = n.Parent)
        {
            var background = cascade.GetComputed<ColorValue>(n, StylingProperties.Background);
            if (background.A == 255)
            {
                chain.Push(background);
                break;
            }

            if (background.A != 0)
            {
                chain.Push(background);
            }
        }

        var resolved = TerminalGuiColorMap.DefaultBackground;
        while (chain.Count > 0)
        {
            resolved = TerminalGuiColorMap.Over(chain.Pop(), resolved);
        }

        return resolved;
    }

    /// <summary><c>font-weight</c>, <c>font-style</c> and <c>text-decoration</c> as a Terminal.Gui text style.</summary>
    internal static TextStyle TextStyleOf(ITreeNode node, ICascadeResult cascade)
    {
        var style = TextStyle.None;
        if (Keyword(node, cascade, StylingProperties.FontWeight) == "bold")
        {
            style |= TextStyle.Bold;
        }

        if (Keyword(node, cascade, StylingProperties.FontStyle) == "italic")
        {
            style |= TextStyle.Italic;
        }

        style |= Keyword(node, cascade, StylingProperties.TextDecoration) switch
        {
            "underline" => TextStyle.Underline,
            "strikethrough" => TextStyle.Strikethrough,
            _ => TextStyle.None,
        };

        return style;
    }

    private static string Keyword(ITreeNode node, ICascadeResult cascade, string property)
        => cascade.TryGetComputed<EnumValue>(node, property, out var value) ? value.Value : string.Empty;

    private static ViewShape ShapeOf(ITreeNode node)
        => IsButton(node) ? ViewShape.Button
            : IsDialog(node) ? ViewShape.Dialog
            : IsTextField(node) ? ViewShape.TextField
            : IsList(node) ? ViewShape.List
            : node.Children.Any() ? ViewShape.Container
            : ViewShape.Leaf;

    private const int DefaultDialogWidth = 40;
    private const int DefaultDialogHeight = 10;

    private static bool IsButton(ITreeNode node)
        => string.Equals(node.Kind, "Button", StringComparison.OrdinalIgnoreCase);

    private static bool IsDialog(ITreeNode node)
        => string.Equals(node.Kind, "Dialog", StringComparison.OrdinalIgnoreCase)
            || string.Equals(node.Kind, "Modal", StringComparison.OrdinalIgnoreCase)
            || string.Equals(node.Kind, "Popup", StringComparison.OrdinalIgnoreCase);

    private static bool IsTextField(ITreeNode node)
        => string.Equals(node.Kind, "TextField", StringComparison.OrdinalIgnoreCase);

    private static bool IsList(ITreeNode node)
        => string.Equals(node.Kind, "List", StringComparison.OrdinalIgnoreCase);

    private static string[] Items(ITreeNode node)
        => node.TryGetAttribute("items", out var v) && v is IEnumerable<object?> seq
            ? seq.Select(i => i?.ToString() ?? string.Empty).ToArray()
            : Array.Empty<string>();

    private static string DialogTitle(ITreeNode node)
        => node.TryGetAttribute("Title", out var title) && title is not null
            ? title.ToString() ?? node.Kind
            : node.Kind;

    private static string Position(ITreeNode node, ICascadeResult cascade)
        => cascade.TryGetComputed<EnumValue>(node, LayoutProperties.Position, out var p) ? p.Value : "static";

    private static double ZIndex(ITreeNode node, ICascadeResult cascade)
        => cascade.TryGetComputed<NumberValue>(node, LayoutProperties.ZIndex, out var z) ? z.Value : 0d;

    private static int InsetCells(ITreeNode node, ICascadeResult cascade, string property)
        => cascade.TryGetComputed<LengthValue>(node, property, out var l) && l.Unit == LengthUnit.Cells
            ? (int)l.Value
            : 0;

    private static string DefaultText(ITreeNode node)
        => node.Underlying?.ToString() ?? node.Kind;

    /// <summary>Dispose every view this projection created and clear the reconciliation map. Later
    /// calls do nothing; <see cref="Project"/> then throws.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        DetachThenDispose(_viewByNode.Values.ToList());
        _viewByNode.Clear();
        _shapeByNode.Clear();
        _fieldTextByNode.Clear();
        _disposed = true;
    }
}

/// <summary>The kind of Terminal.Gui view a node projects to.</summary>
internal enum ViewShape
{
    Leaf,
    Container,
    Button,
    Dialog,
    TextField,
    List,
}
