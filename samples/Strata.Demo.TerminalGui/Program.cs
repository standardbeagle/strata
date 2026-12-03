using Strata;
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
using ITreeNode = Strata.ITreeNode;

// Show-Processes: a full-screen process explorer driven entirely by a stylesheet, sharing the
// Strata cascade engine with the inline Format-Styled (Spectre) demo.
//
// Pipeline:  process rows -> ProcessNode (ITreeNode + IPseudoStateMutable)
//            show-processes.css -> CssStylesheetParser -> IStylesheet
//            Cascade.Compute -> ICascadeResult
//            TerminalGuiProjection -> View tree (reconciled in place across re-cascades)
//            Terminal.Gui keystrokes -> TerminalGuiInputSource -> InteractionHost dispatcher
//                                    -> FocusController -> :focused pseudo-state -> re-cascade
//
// See docs/06-stateful-projection.md for the authoring model.

var cssPath = Path.Combine(AppContext.BaseDirectory, "show-processes.css");
var css = File.ReadAllText(cssPath);

// The "process list". In a real ps-bash command these come from Get-Process; here they are static
// so the sample is self-contained and the stylesheet does all the styling work.
string[] highCpu = ["high-cpu"];
string[] zombie = ["zombie"];

var table = new ProcessNode("Table");
var rows = new[]
{
    new ProcessNode("Process", "system", "running", 2, classes: null),
    new ProcessNode("Process", "chrome", "running", 71, classes: highCpu),
    new ProcessNode("Process", "vim", "running", 1, classes: null),
    new ProcessNode("Process", "old-job", "stopped", 0, classes: zombie),
};
foreach (var row in rows)
{
    table.Add(row);
}

// Shared engine: register both styling and interaction (command:) descriptors.
var registry = StylingProperties.CreateRegistry();
InteractionProperties.RegisterAll(registry);
var stylesheet = new CssStylesheetParser(new CssSelectorLanguage(), registry).Parse(css).ThrowIfErrors();
var cascade = new Cascade(registry);

var projection = new TerminalGuiProjection
{
    // Rows take Terminal.Gui focus so the host can SetFocus() the FocusController's node.
    Focusable = node => node.Kind == "Process",
    TextSelector = node =>
    {
        node.TryGetAttribute("Name", out var name);
        node.TryGetAttribute("Status", out var status);
        node.TryGetAttribute("Cpu", out var cpu);
        return node.Kind == "Process"
            ? $"  {name,-12} {status,-10} cpu:{cpu,3}"
            : string.Empty;
    },
};

// The interaction wiring, shared by the full-screen app and the scripted headless run below.
// A controller toggles a pseudo-state on a row and reports the change; the sink re-cascades only
// what that change can affect, re-projects (the projection reconciles its existing views in place)
// and re-binds the command: subscriptions.
using var input = new TerminalGuiInputSource();
var commands = new CommandRegistry();
using var host = new InteractionHost(input, commands);
var current = cascade.Compute(table, stylesheet);
Action? afterChange = null;

void OnStateChanged(TreeChange change)
{
    current = cascade.Update(current, [change]);
    projection.Project(table, current);
    host.Reconcile(table, current);
    afterChange?.Invoke();
}

var focus = new FocusController(rows, onChange: OnStateChanged);
var selection = new SelectionController(onChange: OnStateChanged);
SampleCommands.RegisterNavigation(commands, focus);
// "toggle-select" is bound in the stylesheet on Process:focused only, so ctx.Node is the focused row.
commands.Register("toggle-select", ctx => selection.Toggle(ctx.Node));

var rootView = projection.Project(table, current);
host.Reconcile(table, current);

// Headless / redirected output (CI, piping): there is no terminal to draw on. With --keys, replay
// the keys through the same input source and print each row's state and computed colors after
// every key; without, build the view tree once and exit.
if (Console.IsOutputRedirected || Console.IsInputRedirected)
{
    var keysArg = Array.IndexOf(args, "--keys");
    if (keysArg < 0 || keysArg + 1 >= args.Length)
    {
        Console.WriteLine(
            $"Show-Processes (headless): projected {projection.LiveViewCount} views, " +
            $"root has {rootView.SubViews.Count} rows. Run in a real terminal for the interactive UI.");
        projection.Dispose();
        return;
    }

    foreach (var name in args[keysArg + 1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
    {
        var key = name switch
        {
            "space" => new Key(KeyCode.Space),
            "down" => new Key(KeyCode.CursorDown),
            "up" => new Key(KeyCode.CursorUp),
            _ when name.Length == 1 && char.IsAsciiLetterLower(name[0]) => new Key((KeyCode)char.ToUpperInvariant(name[0])),
            _ => throw new ArgumentException($"Unknown key '{name}'. Use a letter, space, up or down."),
        };
        var before = host.DispatchCount;
        var eventName = input.HandleKey(key);
        Console.WriteLine($"{eventName} ({(host.DispatchCount == before ? "no binding" : "dispatched")}):");
        foreach (var row in rows)
        {
            row.TryGetAttribute("Name", out var rowName);
            var color = current.GetComputed<ColorValue>(row, StylingProperties.Color);
            var background = current.GetComputed<ColorValue>(row, StylingProperties.Background);
            var states = string.Join(" ", row.PseudoStates.Order(StringComparer.Ordinal).Select(s => ":" + s));
            Console.WriteLine($"  {rowName,-8} {ColorName(color)} on {ColorName(background),-12} {states}");
        }
    }

    projection.Dispose();
    return;
}

var app = Application.Create().Init();
try
{
    using var window = new Window
    {
        Title = "Show-Processes — Strata + Terminal.Gui (q to quit, j/k or arrows to move, space to select)",
        X = 0,
        Y = 0,
        Width = Dim.Fill(),
        Height = Dim.Fill(),
    };

    // After each state change, move Terminal.Gui focus onto the :focused row and redraw.
    afterChange = () =>
    {
        if (focus.Focused is { } focused && projection.TryGetView(focused, out var focusedView))
        {
            focusedView.SetFocus();
        }

        window.SetNeedsDraw();
    };

    window.Add(rootView);

    window.KeyDown += (_, key) =>
    {
        if (key.KeyCode == KeyCode.Q || key.KeyCode == KeyCode.Esc)
        {
            app.RequestStop(window);
            key.Handled = true;
            return;
        }

        // Consume only keys a command: binding used; leave the rest to Terminal.Gui.
        var before = host.DispatchCount;
        input.HandleKey(key);
        if (host.DispatchCount != before)
        {
            key.Handled = true;
        }
    };

    // kill/SIGTERM/a closed terminal: leave the loop so disposing the app restores the terminal.
    using (TerminalSignalGuard.Install(app))
    {
        app.Run(window);
    }
}
finally
{
    projection.Dispose();
    app.Dispose();
}

// The 16 ANSI color names, by palette index (ColorValue.AnsiIndex); "default" for transparent.
static string ColorName(ColorValue color) => color.A == 0
    ? "default"
    : color.AnsiIndex is { } i
        ? new[] { "black", "red", "green", "yellow", "blue", "magenta", "cyan", "white", "gray", "brightred",
            "brightgreen", "brightyellow", "brightblue", "brightmagenta", "brightcyan", "brightwhite" }[i]
        : $"#{color.R:x2}{color.G:x2}{color.B:x2}";

// A process row as a Strata tree node. Reference identity (so the projection's reconciliation map
// and the FocusController's focus ring stay stable) plus IPseudoStateMutable (so focus can toggle
// :focused at runtime). This is the "stateful projection" authoring contract from
// docs/06-stateful-projection.md: nodes must be stable, mutable-pseudo-state objects.
internal sealed class ProcessNode : ITreeNode, IPseudoStateMutable
{
    private readonly List<ProcessNode> _children = new();
    private readonly HashSet<string> _pseudoStates = new(StringComparer.Ordinal);
    private readonly Dictionary<string, object?> _attributes = new(StringComparer.Ordinal);

    public ProcessNode(string kind)
    {
        Kind = kind;
        Classes = new HashSet<string>(StringComparer.Ordinal);
    }

    public ProcessNode(string kind, string name, string status, int cpu, string[]? classes)
        : this(kind)
    {
        _attributes["Name"] = name;
        _attributes["Status"] = status;
        _attributes["Cpu"] = cpu;
        Classes = (classes ?? Array.Empty<string>()).ToHashSet(StringComparer.Ordinal);
    }

    public string Kind { get; }

    public string? Id => null;

    public IReadOnlySet<string> Classes { get; }

    public IReadOnlySet<string> PseudoStates => _pseudoStates;

    public bool AddPseudoState(string state) => _pseudoStates.Add(state);

    public bool RemovePseudoState(string state) => _pseudoStates.Remove(state);

    public ITreeNode? Parent { get; private set; }

    public IEnumerable<ITreeNode> Children => _children;

    public object? Underlying => this;

    public void Add(ProcessNode child)
    {
        child.Parent = this;
        _children.Add(child);
    }

    public bool TryGetAttribute(string name, out object? value)
        => _attributes.TryGetValue(name, out value);
}
