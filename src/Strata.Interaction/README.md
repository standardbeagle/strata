# StandardBeagle.Strata.Interaction

The selector-bound interaction layer for [Strata](https://github.com/standardbeagle/strata): the
`command:` property, `IInputSource` / `HostEvent`, `ICommandRegistry`, and a subscription-diff
dispatcher that wires stylesheet-declared commands to [System.Reactive](https://github.com/dotnet/reactive)
event streams as the cascade changes.

```bash
dotnet add package StandardBeagle.Strata.Interaction --prerelease
```

```css
Table           { command: "navigate-down" when "key.j", "navigate-up" when "key.k"; }
Row:focused     { command: "toggle-select" when "key.space"; }
Row:selected    { background: blue; }
```

```csharp
using Strata.Interaction;

InteractionProperties.RegisterAll(registry);      // the command: property, before parsing

using var input = new InputSource();              // or TerminalGuiInputSource for live keys
var commands = new CommandRegistry();
using var host = new InteractionHost(input, commands);

var focus = new FocusController(rows, onChange: OnChange);       // toggles :focused
var selection = new SelectionController(onChange: OnChange);     // toggles :selected
SampleCommands.RegisterNavigation(commands, focus);              // navigate-down / navigate-up
commands.Register("toggle-select", ctx => selection.Toggle(ctx.Node));

host.Reconcile(root, styles);                     // subscribe the bindings the cascade resolved
input.Push(new HostEvent.Key("key.j", new ConsoleKeyInfo('j', ConsoleKey.J, false, false, false)));

void OnChange(TreeChange change)
{
    styles = cascade.Update(styles, [change]);    // re-match only what the change affects
    host.Reconcile(root, styles);
}
```

The nodes a controller toggles must implement `IPseudoStateMutable`.

Cascade-declared `command:` values attach/detach handlers additively as nodes match. The session
computes the cascade once; each pseudo-state change a controller reports to
`OnPseudoStateChanged` is applied with `ICascade.Update(prior, [change])`, which re-matches only the
nodes that change can affect (`RecascadeCount` counts these passes).
Documentation: the [Terminal.Gui tutorial](https://github.com/standardbeagle/strata/blob/main/docs/guide/tutorial-terminal-gui.md) and the `command`
entry of the [property reference](https://github.com/standardbeagle/strata/blob/main/docs/guide/properties.md). Design background:
[docs/05-interaction-redesign.md](https://github.com/standardbeagle/strata/blob/main/docs/05-interaction-redesign.md).
