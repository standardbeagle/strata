# Tutorial: an interactive Terminal.Gui app

This tutorial builds a full-screen process list: `j`/`k` (or the arrow keys) move a focus cursor,
space selects rows, and the stylesheet decides both how focused and selected rows look and which
keys do what. The program is [`samples/Strata.Demo.TerminalGui`](../../samples/Strata.Demo.TerminalGui);
CI builds it and runs it headless.

You will use:

- `TerminalGuiProjection`, a **stateful** projection: it keeps one Terminal.Gui view per tree node and
  updates those views in place after every re-cascade, so focus survives;
- pseudo-states (`:focused`, `:selected`) that controllers toggle at run time;
- the `command:` property, which binds keys to named commands from the stylesheet;
- `Cascade.Update`, which re-matches only what a change can affect.

Requirements: .NET 10 (Terminal.Gui 2.x ships `net10.0` only).

```bash
dotnet add package StandardBeagle.Strata.Render.TerminalGui --prerelease
dotnet add package StandardBeagle.Strata.Interaction --prerelease
dotnet add package StandardBeagle.Strata.Css --prerelease
dotnet add package StandardBeagle.Strata.Properties.Styling --prerelease
```

## 1. Nodes that keep their identity and can change state

A stateful projection and the interaction controllers both key their state on the node object. So
the tree must hand out **the same node instance** for the same row every time, and a row must let a
controller add and remove pseudo-states. The sample's `ProcessNode` is a small class that does both:
it implements `ITreeNode` and `IPseudoStateMutable`.

```csharp
internal sealed class ProcessNode : ITreeNode, IPseudoStateMutable
{
    private readonly HashSet<string> _pseudoStates = new(StringComparer.Ordinal);
    // ...
    public IReadOnlySet<string> PseudoStates => _pseudoStates;
    public bool AddPseudoState(string state) => _pseudoStates.Add(state);
    public bool RemovePseudoState(string state) => _pseudoStates.Remove(state);
}
```

The tree is a `Table` with four `Process` rows:

```csharp
var table = new ProcessNode("Table");
var rows = new[]
{
    new ProcessNode("Process", "system", "running", 2, classes: null),
    new ProcessNode("Process", "chrome", "running", 71, classes: highCpu),
    new ProcessNode("Process", "vim", "running", 1, classes: null),
    new ProcessNode("Process", "old-job", "stopped", 0, classes: zombie),
};
```

## 2. The stylesheet: looks and keys

[`show-processes.css`](../../samples/Strata.Demo.TerminalGui/show-processes.css) styles rows by
attribute and class, then adds the interactive parts:

```css
Process:focused {
    color: black;
    background: brightcyan;
}

Table {
    command: "navigate-down" when "key.j";
    command: "navigate-up" when "key.k";
    command: "navigate-down" when "key.ArrowDown";
    command: "navigate-up" when "key.ArrowUp";
}

Process:focused {
    command: "toggle-select" when "key.space";
}

Process:selected {
    color: brightwhite;
    background: blue;
}

Process:selected:focused {
    color: black;
    background: brightcyan;
    font-weight: bold;
}
```

`command:` is additive: all four bindings on `Table` apply, even though they are four declarations
of one property. A binding belongs to the node the rule matches. The navigation keys sit on the
`Table`, which always matches. The space binding sits on `Process:focused`, so only the focused row
carries it, and when space is pressed the handler receives that row. Moving focus moves the binding
with it, without any code.

The `command` property comes from the interaction set, registered next to the styling set:

```csharp
var registry = StylingProperties.CreateRegistry();
InteractionProperties.RegisterAll(registry);
var stylesheet = new CssStylesheetParser(new CssSelectorLanguage(), registry).Parse(css).ThrowIfErrors();
var cascade = new Cascade(registry);
```

## 3. The projection

```csharp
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
```

Each call to `projection.Project(table, styles)` walks the tree: a node it has seen keeps its view
and gets new text and colors; a new node gets a new view; a node that is gone has its view removed
and disposed. The Terminal.Gui projection draws `color` and `background` (not bold or underline) and
stacks rows vertically.

## 4. The interaction loop

```csharp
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
```

What happens when you press `j`:

1. `TerminalGuiInputSource.HandleKey` turns the Terminal.Gui key into the event `key.j`.
2. `InteractionHost` has a subscription for every `(node, command, event)` binding the cascade
   resolved. The `Table`'s `navigate-down when key.j` fires, calling the registered handler.
3. `SampleCommands.RegisterNavigation` wired that handler to `focus.MoveNext()`. The
   `FocusController` removes `focused` from the old row, adds it to the next one, and reports each
   change to `OnStateChanged`.
4. `cascade.Update(current, [change])` re-matches only the nodes the stylesheet's selectors say the
   change can affect, here the row itself.
5. `projection.Project` recolors the existing views; `host.Reconcile` moves the `toggle-select`
   subscription to the newly focused row.

In the full-screen app, the window forwards keys and lets Terminal.Gui have the ones no binding used
(so Tab still works):

```csharp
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
```

and `afterChange` moves Terminal.Gui's own focus onto the `:focused` row:

```csharp
afterChange = () =>
{
    if (focus.Focused is { } focused && projection.TryGetView(focused, out var focusedView))
    {
        focusedView.SetFocus();
    }

    window.SetNeedsDraw();
};
```

`app.Run(window)` runs inside `using (TerminalSignalGuard.Install(app))`, so SIGTERM, SIGINT or a
closed terminal ends the loop and the terminal is restored.

## 5. Run it

In a terminal:

```bash
dotnet run --project samples/Strata.Demo.TerminalGui
```

The sample also has a scripted mode for when there is no terminal: with output redirected and
`--keys`, it pushes the keys through the same `TerminalGuiInputSource` and prints each row's state and
computed colors after every key. This is the output of
`dotnet run --project samples/Strata.Demo.TerminalGui -- --keys j,space,j,j,space,k,x | cat`:

```
key.j (dispatched):
  system   black on brightcyan   :focused
  chrome   brightyellow on default      
  vim      brightgreen on default      
  old-job  gray on default      
key.space (dispatched):
  system   black on brightcyan   :focused :selected
  chrome   brightyellow on default      
  vim      brightgreen on default      
  old-job  gray on default      
key.j (dispatched):
  system   brightwhite on blue         :selected
  chrome   black on brightcyan   :focused
  vim      brightgreen on default      
  old-job  gray on default      
key.j (dispatched):
  system   brightwhite on blue         :selected
  chrome   brightyellow on default      
  vim      black on brightcyan   :focused
  old-job  gray on default      
key.space (dispatched):
  system   brightwhite on blue         :selected
  chrome   brightyellow on default      
  vim      black on brightcyan   :focused :selected
  old-job  gray on default      
key.k (dispatched):
  system   brightwhite on blue         :selected
  chrome   black on brightcyan   :focused
  vim      brightwhite on blue         :selected
  old-job  gray on default      
key.x (no binding):
  system   brightwhite on blue         :selected
  chrome   black on brightcyan   :focused
  vim      brightwhite on blue         :selected
  old-job  gray on default      
```

Read it against the stylesheet:

- The first `j` focuses the first row (from no focus, "down" starts at the top).
- Space on `system` selects it; `Process:selected:focused` (two pseudo-classes) outranks
  `Process:focused` and `Process:selected`, so it keeps the cursor colors.
- When focus moves on, `system` falls back to `Process:selected`: bright white on blue.
- `chrome` shows `Process.high-cpu` (bright yellow) whenever it is not focused; `old-job` shows
  `Process.zombie` (gray).
- `x` has no binding, so `DispatchCount` does not change and the full-screen app would pass the key to
  Terminal.Gui.

Without `--keys` the headless run builds the view tree once and prints:

```
Show-Processes (headless): projected 5 views, root has 4 rows. Run in a real terminal for the interactive UI.
```

## Where to go next

- Other events and key names: the `command` entry in the [property reference](properties.md).
- Pseudo-classes and specificity: the [selector reference](selectors.md).
- The same kind of app from PowerShell, with buttons, text fields and lists: `Show-StrataApp` in the
  [Strata.PowerShell README](../../src/Strata.PowerShell/README.md) and
  `samples/Strata.Demo.PowerShell/db-query.ps1`.
- Design notes: [docs/06-stateful-projection.md](../06-stateful-projection.md).
