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

    /// <summary>Copy each bound list's resolved array into its <c>items</c> attribute for the projection.</summary>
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
    /// the two-way binding; <see cref="WriteFieldValue"/> is the other half).
    /// </summary>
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
                var text = node is JsonValue value && value.TryGetValue<string>(out var s) ? s : node?.ToJsonString() ?? string.Empty;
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
    public static bool RouteKey(Key key, TerminalGuiInputSource input, InteractionHost interaction)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(interaction);
        var before = interaction.DispatchCount;
        input.HandleKey(key);
        return interaction.DispatchCount != before;
    }

    /// <summary>Write a widget's value back to the store at its <c>bind-value</c> path, if it has one.</summary>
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

    /// <summary>
    /// Run the app: build the UI, enter the Terminal.Gui loop, and block until the user quits
    /// (Esc). When stdio is redirected (CI/headless), project once and return a summary instead.
    /// </summary>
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

        var registry = StylingProperties.CreateRegistry();
        InteractionProperties.RegisterAll(registry);
        var css = File.ReadAllText(cssPath);
        var stylesheet = new CssStylesheetParser(new CssSelectorLanguage(), registry).Parse(css, cssPath).Stylesheet;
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
            Rebind();
            var view = projection.Project(root, cascade.Compute(root, stylesheet));
            return $"Strata interactive (headless): projected {projection.LiveViewCount} views, " +
                   $"root has {view.SubViews.Count} children. Run in a real terminal for the UI.";
        }

        return host.RunLoop(stylesheet, cascade, projection, Rebind);
    }

    private string RunLoop(
        IStylesheet stylesheet,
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
            var tracker = new StrataCascadeTracker(cascade, stylesheet, _root);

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
