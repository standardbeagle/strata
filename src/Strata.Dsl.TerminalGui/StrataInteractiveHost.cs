using System.Text.Json.Nodes;
using Strata.Core;
using Strata.Css;
using Strata.Interaction;
using Strata.Properties.Styling;
using Strata.Render.TerminalGui;
using Terminal.Gui.App;
using Terminal.Gui.Drivers;
using Terminal.Gui.Input;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace Strata.Dsl.TerminalGui;

/// <summary>
/// Runs a full-screen interactive Strata app on Terminal.Gui. Binds the reactive store into the UI,
/// reconciles the view tree on every store change, and routes native widget events to store writes
/// and author callbacks. The <see cref="Run"/> loop needs a real terminal; the binding/write
/// helpers are split out so they unit-test without a driver.
/// </summary>
public sealed class StrataInteractiveHost
{
    /// <summary>The most stylesheet diagnostics listed at the bottom of the window.</summary>
    private const int MaxDiagnosticLines = 5;

    private readonly StrataElement _root;
    private readonly StrataStore _store;
    private readonly Action<string, StrataUiEvent> _invokeHandler;
    private readonly string[] _commandNames;

    private StrataInteractiveHost(
        StrataElement root,
        StrataStore store,
        Action<string, StrataUiEvent> invokeHandler,
        IEnumerable<string>? commandNames)
    {
        _root = root;
        _store = store;
        _invokeHandler = invokeHandler;
        _commandNames = commandNames?.ToArray() ?? Array.Empty<string>();
    }

    /// <summary>Copy each bound list's resolved array into its <c>items</c> attribute for the
    /// projection: every <c>List</c> element in the tree with a <c>bind-data</c> path gets the
    /// matched array's entries as strings. A path that resolves to no array leaves <c>items</c> as it was.</summary>
    /// <param name="element">The root of the (sub)tree to bind.</param>
    /// <param name="state">The store state the paths are evaluated against.</param>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> or <paramref name="state"/>
    /// is <see langword="null"/>.</exception>
    /// <remarks>An invalid JSONPath in a binding, or one past the limits of <c>JsonPathSelectorLanguage.Parse</c>, throws a <see cref="FormatException"/>.</remarks>
    public static void BindListItems(StrataElement element, JsonObject state)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(state);
        if (element.Kind == "List" && element.TryGetAttribute("bind-data", out var path) && path is string p)
        {
            var node = ResolveFirst(p, state);
            if (node is JsonArray array)
            {
                element.SetAttribute("items", array.Select(n => (object?)(n?.ToString())).ToArray());
            }
        }

        foreach (var child in element.Children)
        {
            if (child is StrataElement strataChild)
            {
                BindListItems(strataChild, state);
            }
        }
    }

    /// <summary>
    /// Copy each bound text field's store value into its <c>text</c> attribute for the projection,
    /// so a field shows its initial value and follows later store writes (the store-to-field half of
    /// the two-way binding; <see cref="WriteFieldValue"/> is the other half). A path that matches
    /// nothing sets the text to empty; a non-string value is written as its JSON.
    /// </summary>
    /// <param name="element">The root of the (sub)tree to bind; <c>TextField</c> elements with a
    /// <c>bind-value</c> path are updated.</param>
    /// <param name="state">The store state the paths are evaluated against.</param>
    /// <exception cref="ArgumentNullException"><paramref name="element"/> or <paramref name="state"/>
    /// is <see langword="null"/>.</exception>
    /// <remarks>An invalid JSONPath in a binding, or one past the limits of <c>JsonPathSelectorLanguage.Parse</c>, throws a <see cref="FormatException"/>.</remarks>
    public static void BindFieldValues(StrataElement element, JsonObject state)
    {
        ArgumentNullException.ThrowIfNull(element);
        ArgumentNullException.ThrowIfNull(state);
        var pending = new Stack<StrataElement>();
        pending.Push(element);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (current.Kind == "TextField" && current.TryGetAttribute("bind-value", out var path) && path is string p)
            {
                var node = ResolveFirst(p, state);
                var text = node is JsonValue value && value.TryGetValue<string>(out var s) ? s : JsonText(node);
                current.SetAttribute("text", text);
            }

            foreach (var child in current.Children)
            {
                if (child is StrataElement strataChild)
                {
                    pending.Push(strataChild);
                }
            }
        }
    }

    /// <summary>
    /// Feed a Terminal.Gui key to the interaction layer and report whether a <c>command:</c> binding
    /// consumed it. An unbound key returns <see langword="false"/> so the caller leaves it to
    /// Terminal.Gui: Tab and the arrows move focus, Enter presses the focused button, typing reaches
    /// the focused field.
    /// </summary>
    /// <param name="key">The Terminal.Gui key.</param>
    /// <param name="input">The input source the key is pushed onto.</param>
    /// <param name="interaction">The dispatcher subscribed to <paramref name="input"/>; its
    /// <see cref="InteractionHost.DispatchCount"/> tells whether a handler ran.</param>
    /// <returns><see langword="true"/> if a command handler ran for the key.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public static bool RouteKey(Key key, TerminalGuiInputSource input, InteractionHost interaction)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(interaction);
        var before = interaction.DispatchCount;
        input.HandleKey(key);
        return interaction.DispatchCount != before;
    }

    /// <summary>Write a widget's value back to the store at its <c>bind-value</c> path, if it has one
    /// (the field-to-store half of the two-way binding).</summary>
    /// <param name="field">The element whose widget changed.</param>
    /// <param name="store">The store to write to; it raises <see cref="StrataStore.Changed"/> if the value changed.</param>
    /// <param name="value">The widget's new text.</param>
    /// <exception cref="ArgumentNullException"><paramref name="field"/> or <paramref name="store"/>
    /// is <see langword="null"/>.</exception>
    public static void WriteFieldValue(StrataElement field, StrataStore store, string value)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(store);
        if (field.TryGetAttribute("bind-value", out var path) && path is string p)
        {
            store.Set(p, value);
        }
    }

    /// <summary>
    /// Build the <see cref="CommandHandler"/> that bridges a CSS <c>command:</c> keymap named
    /// <paramref name="name"/> to the author's dispatcher: when the command fires, invoke the
    /// PowerShell handler registered under <c>cmd:&lt;name&gt;</c> with the focused element.
    /// </summary>
    /// <param name="name">The command name.</param>
    /// <param name="store">The store passed on in each <see cref="StrataUiEvent"/>.</param>
    /// <param name="fallback">The element reported when the firing node is not a <see cref="StrataElement"/>.</param>
    /// <param name="invoke">Called with <c>cmd:&lt;name&gt;</c> and the event.</param>
    /// <returns>The handler to register under <paramref name="name"/>.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    public static CommandHandler MakeCommandHandler(
        string name, StrataStore store, StrataElement fallback, Action<string, StrataUiEvent> invoke)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(fallback);
        ArgumentNullException.ThrowIfNull(invoke);
        return ctx => invoke($"cmd:{name}", new StrataUiEvent(store, ctx.Node as StrataElement ?? fallback, null));
    }

    private static JsonNode? ResolveFirst(string jsonPath, JsonObject state)
    {
        var result = Strata.JsonPath.JsonPathGuard.Evaluate(Strata.JsonPath.JsonPathGuard.Parse(jsonPath), state);
        if (result is null)
        {
            return null;
        }

        foreach (var match in result.Matches)
        {
            return match.Value;
        }

        return null;
    }

    private static string JsonText(JsonNode? node)
    {
        try
        {
            return node?.ToJsonString() ?? string.Empty;
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException)
        {
            return string.Empty; // nested past the serializer's depth limit
        }
    }

    /// <summary>
    /// Run the app: build the UI, enter the Terminal.Gui loop, and block until the user quits
    /// (Esc) or a stop signal arrives. When stdio is redirected (CI/headless), project once and
    /// return a summary instead. Blocks the calling thread; store changes made from other threads
    /// are marshalled onto the UI loop.
    /// </summary>
    /// <param name="root">The element tree to show.</param>
    /// <param name="cssPath">Path of the stylesheet file, read once. Problems in it are recovered
    /// from as CSS does and reported: listed at the bottom of the window (the first
    /// <c>5</c>), or after the summary when headless, each as <c>path:line:column: message</c>.</param>
    /// <param name="store">The reactive store; each change repaints.</param>
    /// <param name="invokeHandler">Called with a handler id (a widget's <c>on-select</c>,
    /// <c>on-change</c> or <c>on-enter</c> value, or <c>cmd:&lt;name&gt;</c>) and the event.</param>
    /// <param name="commandNames">The <c>command:</c> names to route to
    /// <paramref name="invokeHandler"/>, or <see langword="null"/> for none.</param>
    /// <returns><c>ok</c> after the interactive loop ends, or when headless a one-line summary
    /// followed by the stylesheet's diagnostics, one per line.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="root"/>, <paramref name="cssPath"/>,
    /// <paramref name="store"/> or <paramref name="invokeHandler"/> is <see langword="null"/>.</exception>
    /// <exception cref="IOException">The stylesheet cannot be read.</exception>
    public static string Run(
        StrataElement root,
        string cssPath,
        StrataStore store,
        Action<string, StrataUiEvent> invokeHandler,
        IEnumerable<string>? commandNames = null)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(cssPath);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(invokeHandler);

        var host = new StrataInteractiveHost(root, store, invokeHandler, commandNames);
        var (registry, parsed) = LoadStylesheet(cssPath);
        var cascade = new Cascade(registry);
        using var projection = new TerminalGuiProjection { TextSelector = StrataText.ForNode };

        void Rebind()
        {
            StrataBinder.Apply(root, store.State);
            BindListItems(root, store.State);
            BindFieldValues(root, store.State);
        }

        if (Console.IsOutputRedirected || Console.IsInputRedirected)
        {
            return RunHeadless(root, parsed, cascade, projection, Rebind);
        }

        return host.RunLoop(parsed, cascade, projection, Rebind);
    }

    /// <summary>Read and parse the stylesheet with the registry the host cascades with.</summary>
    internal static (IPropertyRegistry Registry, CssParseResult Parsed) LoadStylesheet(string cssPath)
    {
        var registry = StylingProperties.CreateRegistry();
        LayoutProperties.RegisterAll(registry);
        InteractionProperties.RegisterAll(registry);
        var css = File.ReadAllText(cssPath);
        return (registry, new CssStylesheetParser(new CssSelectorLanguage(), registry).Parse(css, cssPath));
    }

    /// <summary>Project once and describe the result, followed by the stylesheet's diagnostics,
    /// one per line (<c>path:line:column: message</c>).</summary>
    internal static string RunHeadless(
        StrataElement root,
        CssParseResult parsed,
        Cascade cascade,
        TerminalGuiProjection projection,
        Action rebind)
    {
        rebind();
        var view = projection.Project(root, cascade.Compute(root, parsed.Stylesheet));
        var summary = $"Strata interactive (headless): projected {projection.LiveViewCount} views, " +
                      $"root has {view.SubViews.Count} children. Run in a real terminal for the UI.";
        return parsed.Diagnostics.Count == 0
            ? summary
            : summary + Environment.NewLine + DiagnosticsText(parsed.Diagnostics);
    }

    /// <summary>The diagnostics, one per line, as <see cref="CssDiagnostic.ToString"/> gives them.</summary>
    internal static string DiagnosticsText(IReadOnlyList<CssDiagnostic> diagnostics)
        => string.Join(Environment.NewLine, diagnostics.Select(d => d.ToString()));

    private string RunLoop(
        CssParseResult parsed,
        Cascade cascade,
        TerminalGuiProjection projection,
        Action rebind)
    {
        EventHandler? onStoreChanged = null;
        var app = Application.Create().Init();
        try
        {
            using var window = new Window { Width = Dim.Fill(), Height = Dim.Fill() };

            using var input = new TerminalGuiInputSource();
            var commands = new CommandRegistry();
            foreach (var name in _commandNames)
            {
                commands.Register(name, MakeCommandHandler(name, _store, _root, _invokeHandler));
            }
            using var interaction = new InteractionHost(input, commands);

            // The first frame is a full cascade; each store-driven repaint updates it with the
            // tree changes since (rebound attributes and classes, mutations made by handlers).
            var tracker = new StrataCascadeTracker(cascade, parsed.Stylesheet, _root);

            void Render()
            {
                rebind();
                var current = tracker.Refresh();
                projection.Project(_root, current);
                interaction.Reconcile(_root, current);
                WireWidgetEvents(projection);
                window.SetNeedsDraw();
            }

            onStoreChanged = (_, _) => app.Invoke(Render);
            _store.Changed += onStoreChanged;

            rebind();
            var initial = tracker.Refresh();
            var rootView = projection.Project(_root, initial);
            window.Add(rootView);

            // The stylesheet's problems stay on screen, below the UI, until the file is fixed: the
            // full-screen app hides anything written to the console before it started (the live
            // host lists them after every frame for the same reason).
            if (parsed.Diagnostics.Count > 0)
            {
                var lines = Math.Min(parsed.Diagnostics.Count, MaxDiagnosticLines);
                var text = DiagnosticsText(parsed.Diagnostics.Take(lines).ToArray());
                if (parsed.Diagnostics.Count > lines)
                {
                    text += Environment.NewLine + $"… and {parsed.Diagnostics.Count - lines} more stylesheet problems";
                    lines++;
                }

                window.Add(new Label
                {
                    HotKeySpecifier = new System.Text.Rune(0xFFFF), // an '_' in a message is text
                    Text = text,
                    X = 0,
                    Y = Pos.AnchorEnd(lines),
                    Width = Dim.Fill(),
                    Height = lines,
                });
            }
            interaction.Reconcile(_root, initial);
            WireWidgetEvents(projection);

            window.KeyDown += (_, key) =>
            {
                if (key.KeyCode == KeyCode.Esc)
                {
                    app.RequestStop(window);
                    key.Handled = true;
                    return;
                }

                // Only a key a command: binding used is consumed. Marking every mappable key handled
                // starved Terminal.Gui: Tab never moved focus, Enter never reached a focused button.
                if (RouteKey(key, input, interaction))
                {
                    key.Handled = true;
                }
            };

            // A stop signal (kill, a closed terminal) ends the loop so disposing the app below restores the
            // terminal, instead of leaving it in the alternate screen with echo off.
            using (TerminalSignalGuard.Install(app))
            {
                app.Run(window);
            }

            return "ok";
        }
        finally
        {
            if (onStoreChanged is not null)
            {
                _store.Changed -= onStoreChanged;
            }

            app.Dispose();
        }
    }

    /// <summary>
    /// The item on <paramref name="list"/>'s selected row, or <see langword="null"/> with none
    /// selected: what an <c>on-enter</c> handler receives when Enter accepts the list.
    /// </summary>
    /// <param name="list">The list view.</param>
    /// <returns>The selected row's item, or <see langword="null"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="list"/> is <see langword="null"/>.</exception>
    public static object? SelectedItem(ListView list)
    {
        ArgumentNullException.ThrowIfNull(list);
        var source = list.Source;
        return list.SelectedItem is int row && source is not null && row >= 0 && row < source.Count
            ? source.ToList()[row]
            : null;
    }

    // Views whose widget events are wired, keyed by the view (weakly): a view rebuilt for the same
    // element is a new view and gets wired, and a disposed view is not kept alive.
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<View, object> _wired = new();

    private void WireWidgetEvents(TerminalGuiProjection projection) => WireNode(_root, projection);

    private void WireNode(StrataElement element, TerminalGuiProjection projection)
    {
        if (projection.TryGetView(element, out var view) && !_wired.TryGetValue(view, out _))
        {
            switch (view)
            {
                case Button button when element.TryGetAttribute("on-select", out var id) && id is string sid:
                    button.Accepted += (_, _) => _invokeHandler(sid, new StrataUiEvent(_store, element, null));
                    _wired.Add(view, element);
                    break;
                case TextField field when element.TryGetAttribute("bind-value", out _) || element.TryGetAttribute("on-change", out _):
                    // View.TextChanged is a plain EventHandler (no typed args); read the current text directly.
                    field.TextChanged += (_, _) =>
                    {
                        var text = field.Text ?? string.Empty;
                        WriteFieldValue(element, _store, text);
                        if (element.TryGetAttribute("on-change", out var cid) && cid is string scid)
                        {
                            _invokeHandler(scid, new StrataUiEvent(_store, element, text));
                        }
                    };
                    _wired.Add(view, element);
                    break;
                case ListView list when element.TryGetAttribute("on-enter", out var id) && id is string lid:
                    // Enter (or a double click) on a row accepts the list; the event carries the row's item.
                    list.Accepted += (_, _) => _invokeHandler(lid, new StrataUiEvent(_store, element, SelectedItem(list)));
                    _wired.Add(view, element);
                    break;
            }
        }

        foreach (var child in element.Children)
        {
            if (child is StrataElement strataChild)
            {
                WireNode(strataChild, projection);
            }
        }
    }
}
