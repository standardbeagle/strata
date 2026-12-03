using Spectre.Console;
using Strata.Core;
using Strata.Css;
using Strata.Render.Spectre;

namespace Strata.Dsl;

/// <summary>
/// Drives a live, reactive Strata dashboard. Parses the stylesheet once, then re-renders the UI
/// tree to an <see cref="IAnsiConsole"/> every time the store's state changes: rebind data → run
/// the cascade → clear → write. The author owns their own sampling loop and pushes updates into
/// the store; the host reacts.
/// </summary>
/// <remarks>
/// The first frame runs a full cascade; every later frame updates the previous result with the
/// tree changes since (the attributes and classes the rebind changed, plus any mutation the
/// author made), through a <see cref="StrataCascadeTracker"/>. A frame is drawn synchronously on
/// the thread that changed the store; change the store from one thread at a time.
/// </remarks>
public sealed class StrataLiveHost : IDisposable
{
    private readonly StrataElement _root;
    private readonly StrataStore _store;
    private readonly IAnsiConsole _console;
    private readonly StrataCascadeTracker _tracker;
    private readonly SpectreProjection _projection;
    private readonly string[] _diagnosticLines;
    private bool _disposed;

    private StrataLiveHost(StrataElement root, string cssPath, StrataStore store, IAnsiConsole console)
    {
        _root = root;
        _store = store;
        _console = console;

        var registry = DslStylesheet.CreateRegistry();
        var parsed = DslStylesheet.Load(cssPath, registry, Path.GetFileName(cssPath));
        Diagnostics = parsed.Diagnostics;
        _diagnosticLines = parsed.Diagnostics.Select(d => d.ToString()).ToArray();
        _tracker = new StrataCascadeTracker(new Cascade(registry), parsed.Stylesheet, root);
        _projection = new SpectreProjection { TextSelector = StrataText.ForNode };
    }

    /// <summary>Attach a live host that renders to the shared <see cref="AnsiConsole.Console"/>.</summary>
    /// <param name="root">The element tree to render.</param>
    /// <param name="cssPath">Path of the stylesheet file, read once.</param>
    /// <param name="store">The store whose changes trigger a repaint.</param>
    /// <returns>The attached host, after its first frame; dispose it to detach.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="IOException">The stylesheet cannot be read (<see cref="FileNotFoundException"/>
    /// when it does not exist).</exception>
    public static StrataLiveHost Attach(StrataElement root, string cssPath, StrataStore store)
        => Attach(root, cssPath, store, AnsiConsole.Console);

    /// <summary>
    /// Attach a live host: subscribe to the store, render once immediately, and return the host as
    /// an <see cref="IDisposable"/> that unsubscribes when disposed.
    /// </summary>
    /// <param name="root">The element tree to render.</param>
    /// <param name="cssPath">Path of the stylesheet file, read once.</param>
    /// <param name="store">The store whose changes trigger a repaint.</param>
    /// <param name="console">The console each frame is written to.</param>
    /// <returns>The attached host, after its first frame.</returns>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="IOException">The stylesheet cannot be read (<see cref="FileNotFoundException"/>
    /// when it does not exist).</exception>
    public static StrataLiveHost Attach(StrataElement root, string cssPath, StrataStore store, IAnsiConsole console)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(console);

        var host = new StrataLiveHost(root, cssPath, store, console);
        store.Changed += host.OnStoreChanged;
        host.Render();
        return host;
    }

    /// <summary>
    /// The stylesheet's problems, each with its line and column. The bad parts are dropped (CSS
    /// error recovery) and every frame lists these below the UI until the file is fixed: a live
    /// dashboard clears the screen, so a warning printed once would never be seen.
    /// </summary>
    public IReadOnlyList<CssDiagnostic> Diagnostics { get; }

    /// <summary>The host's cascade tracker: its counts show how each frame was cascaded.</summary>
    internal StrataCascadeTracker Tracker => _tracker;

    private void OnStoreChanged(object? sender, EventArgs e) => Render();

    /// <summary>Rebind state, re-cascade, and repaint the console: clear it (only when it is a
    /// terminal or supports ANSI), write the tree, then the stylesheet's diagnostics.</summary>
    /// <remarks>An invalid JSONPath in a binding throws here; see <see cref="StrataBinder.Apply"/>.</remarks>
    public void Render()
    {
        StrataBinder.Apply(_root, _store.State);
        var result = _tracker.Refresh();
        ClearScreen(_console);
        _console.Write(_projection.Project(_root, result, new Strata.Layout.Yoga.Size(_console.Profile.Width, -1)));
        foreach (var line in _diagnosticLines)
        {
            _console.Write(new Text(line + Environment.NewLine, new Style(Color.Yellow)));
        }
    }

    /// <summary>
    /// Clear before a repaint, but only where clearing means something. With ANSI support Spectre
    /// writes an escape sequence; without it Spectre falls back to <see cref="System.Console.Clear"/>,
    /// which on Windows throws "The handle is invalid" when output is redirected (a log, a pipe,
    /// a test's StringWriter). Output that is not a terminal just gets each frame appended.
    /// </summary>
    internal static void ClearScreen(IAnsiConsole console)
    {
        var capabilities = console.Profile.Capabilities;
        if (capabilities.Ansi || (console.Profile.Out.IsTerminal && !System.Console.IsOutputRedirected))
        {
            console.Clear();
        }
    }

    /// <summary>Stop reacting to store changes. Later calls do nothing; <see cref="Render"/> still
    /// works.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _store.Changed -= OnStoreChanged;
        _disposed = true;
    }
}
