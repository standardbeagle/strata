# StandardBeagle.Strata.Render.TerminalGui

A [Terminal.Gui v2](https://github.com/gui-cs/Terminal.Gui) projection for
[Strata](https://github.com/standardbeagle/strata): reconciles a styled tree into a full-screen
`View` tree, sharing the cascade engine with the Spectre projection.

```bash
dotnet add package StandardBeagle.Strata.Render.TerminalGui --prerelease
```

Terminal.Gui 2.x ships `net10.0` only, so this package targets `net10.0` and is not AOT- or
trim-compatible.

```csharp
using Strata.Render.TerminalGui;

using var projection = new TerminalGuiProjection();
View view = projection.Project(root, cascadeResult);   // IProjection<View>: mount it once in a Window

// After each re-cascade, Project again: existing views are updated in place.
projection.Project(root, cascade.Update(cascadeResult, changes));

// Terminal.Gui keys as Strata events ("key.j", "key.space", "key.ctrl+c") for an InteractionHost:
using var input = new TerminalGuiInputSource();
window.KeyDown += (_, key) => input.HandleKey(key);
```

The projection keeps one view per node and reconciles across cascade runs (a React-style diff), so
focus and selection survive re-cascades as long as your nodes keep their identity. It draws `color`
and `background`, places `position: absolute` nodes at `top`/`left`, honors `z-index`, and stacks
everything else vertically. `Button`, `TextField`, `List` and `Dialog`/`Modal`/`Popup` nodes become
the matching Terminal.Gui controls.

Documentation: the [Terminal.Gui tutorial](https://github.com/standardbeagle/strata/blob/main/docs/guide/tutorial-terminal-gui.md) builds an interactive
app with focus, selection and stylesheet-bound commands.
