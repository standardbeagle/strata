# Stateful Projection Authoring — Terminal.Gui v2

**Status:** Phase 7
**Scope:** `Strata.Render.TerminalGui`, the `Show-Processes` full-screen sample, and the live input wiring into the Phase 5/6 interaction layer.

This document explains how to author and drive a *stateful* projection — one whose output objects survive across cascade runs and carry their own state (focus, layout, a driver-side display cache). It is the Terminal.Gui counterpart to the stateless Spectre projection (`docs/03-tech-design.md` §5.1).

## 1. Stateless vs stateful projections

The Spectre projection (`SpectreProjection : IProjection<IRenderable>`) is **stateless**: given the same `(root, cascade)` it rebuilds an equivalent `IRenderable` every call, and the host writes it once. There is nothing to preserve between renders.

Terminal.Gui is different. A `View` is a **stateful object**: it owns focus, layout position, and a driver-side display cache. Rebuilding the view tree on every cascade would discard focus and flicker. So `TerminalGuiProjection : IProjection<View>` **reconciles** instead of rebuilding — the React-style diff sketched in `docs/03-tech-design.md` §5.2, now implemented.

## 2. The reconciliation algorithm

The projection keeps one persistent `View` per logical node, keyed by node identity:

```csharp
private readonly Dictionary<ITreeNode, View> _viewByNode = new();
```

On each `Project(root, cascade)` it walks the tree:

- **New node** (not in the map): create a view, add it to the parent, record it.
- **Existing node**: keep the view; refresh only its mutable, cascade-derived state (`Text`, `ColorScheme`). The view instance — and therefore its focus and layout — is preserved.
- **Removed node** (in the map but no longer in the tree): remove its view from the parent, `Dispose()` it, drop it from the map.

Leaf nodes (no children) project to a `Label`; container nodes project to a plain `View` that stacks its children vertically. A node whose shape changes (a leaf gains children, or the reverse) gets its view rebuilt, and a node that moves to another parent takes its view with it.

Only interactive kinds (`Button`, `TextField`, `List`, dialogs) take Terminal.Gui focus by default; static text does not, so Tab moves between controls. A host that wants plain rows focusable (to `SetFocus()` the `FocusController`'s node) sets `Focusable`. Projected text is data, so the `_` hotkey marker is turned off on every view the projection creates.

### Why identity matters

Reconciliation rests on `ITreeNode` identity being **stable across cascade runs** (the Phase 0 design guarantee). The same logical node must compare equal between cascades for its view — and the focus living on it — to survive. Adapters must return cached, reference-stable wrappers (or value-equal nodes). If a node is rebuilt fresh each cascade, the projection sees it as "removed + added" and focus is lost.

This is the single authoring contract for a stateful projection: **nodes must be stable, mutable-pseudo-state objects.** The `Show-Processes` sample's `ProcessNode` is reference-identity + `IPseudoStateMutable`, which is exactly what `FocusController` (focus ring) and the projection (reconciliation map) both require.

## 3. Mid-phase decision: diff reconciliation, not the fallback

The plan (`docs/04-plan.md` §Phase 7) flagged this as the highest-risk phase and authorised a fallback — tear-down-and-recreate on each cascade with a focus-restoration heuristic — if clean diff reconciliation proved intractable, with a decision checkpoint at mid-phase.

**Decision: diff reconciliation was taken; the fallback was not needed.** Terminal.Gui v2's `View` exposes everything the diff requires:

- mutable `View.Text` and `View.ColorScheme` for in-place update,
- a `View.Subviews` collection with `Add` / `Remove`,
- `View.Dispose()` for removed-node cleanup.

In-place update is therefore straightforward and there was no need to accept lost focus. The shipped path is the diff. The fallback remains documented here only as the contingency it was.

## 4. The re-cascade loop

A host drives the loop:

1. Compute the cascade → `Project(root, cascade)` builds (or reconciles) the view tree.
2. A keystroke arrives, the dispatcher fires a command, a controller toggles a pseudo-state.
3. The controller's change sink re-cascades and calls `Project` again — which **reconciles in place**, re-styling the affected node's existing view.
4. The host drives Terminal.Gui focus onto the newly `:focused` node via `projection.TryGetView(node, out var view)` → `view.SetFocus()`.

The first pass is a full `Cascade.Compute`; every later one is `Cascade.Update(prior, changes)` (see `src/Strata.Core/Cascade.cs` and spec §4.3), which re-matches only the nodes the stylesheet's selectors say a change can affect and equals a fresh compute:

- `InteractiveSession.OnPseudoStateChanged(change)` updates with the one change the controller reported; `RecascadeCount` counts these passes. On a 51-node table (`InteractiveSessionUpdateTests`), a `:selected` toggle under a 6-rule sheet of compound selectors makes 3 `Matches` calls where a compute makes 177. Add `Row:focused + Row` (a sibling combinator) and a toggle re-matches the row and the row after it, the only one whose `+` step it can change: 11 calls on row 10 or row 48, against 277 for a compute (before dependency paths, row 10 re-matched every row after it: 220 calls).
- The DSL hosts (`StrataLiveHost`, `StrataInteractiveHost`) repaint through `StrataCascadeTracker`: the root `StrataElement` records every mutation in its tree (rebound attributes and classes, pseudo-states, appended children) and each repaint updates with those changes. A tree whose changes are unknown (a root with a parent, or more than 4096 changes between repaints) is computed again.
- The Terminal.Gui sample's focus sink does the same with the `TreeChange` it receives.

## 5. Live terminal input — the Phase 6 deferral, now wired

Phase 6 (`docs/05-interaction-redesign.md`) built the interaction layer — `IInputSource`, `InteractionHost`, `FocusController`, `SelectionController` — but drove it from a *programmatic* input source, deferring the live terminal raw-mode layer to Phase 7.

Phase 7 supplies it: `TerminalGuiInputSource : IInputSource`. It adapts Terminal.Gui v2 keystrokes into Strata `HostEvent.Key`s and pushes them onto the same `IInputSource` the interaction layer already speaks. Wire it to a `View.KeyDown` event:

```csharp
window.KeyDown += (_, key) =>
{
    var before = interaction.DispatchCount;
    input.HandleKey(key);              // "key.j", "key.ArrowDown", "key.ctrl+c", ...
    if (interaction.DispatchCount != before) key.Handled = true;
};
```

Mark a key handled only when a binding used it. Terminal.Gui delivers a key to the focused view
first and to the window's `KeyDown` after; Tab navigation and Enter-on-a-button run after that, so a
handler that swallows every key leaves the app with no keyboard navigation.

Wrap `Application.Run` in `using (TerminalSignalGuard.Install())`: a SIGTERM/SIGINT/SIGHUP then ends
the loop and the `finally { Application.Shutdown(); }` restores the terminal, instead of the process
dying in the alternate screen with echo off.

The keystroke flows: `Terminal.Gui Key → TerminalGuiInputSource → InteractionHost dispatcher → command → FocusController → :focused → re-cascade → reconcile`. The whole interaction layer runs unchanged; only the input *source* is new.

### Event-name mapping

`HandleKey` translates a `Key` into the closed event-name DSL the `command:` property and `KeyBindingMap` already use:

| Terminal.Gui key | Event name |
|---|---|
| `j`, `J`, Shift+`j` | `key.j` |
| Cursor up / down / left / right | `key.ArrowUp` / `key.ArrowDown` / `key.ArrowLeft` / `key.ArrowRight` |
| Space | `key.space` |
| Enter / Esc / Tab | `key.enter` / `key.esc` / `key.tab` |
| Ctrl+`c` | `key.ctrl+c` |
| Alt+`x` | `key.alt+x` |
| Ctrl+Down, Shift+Tab | `key.ctrl+ArrowDown`, `key.shift+tab` |
| Backspace / Delete / Insert | `key.backspace` / `key.delete` / `key.insert` |
| Home / End / PageUp / PageDown | `key.home` / `key.end` / `key.pageup` / `key.pagedown` |
| F1 … F12 | `key.f1` … `key.f12` |

Letters always lower-case (so a binding fires regardless of caps state; Shift is still carried on the `ConsoleKeyInfo` payload); other printable characters carry Shift in the character itself (`key.!`). Named keys carry it as `shift+`. Modifier order is fixed (`ctrl+`, `alt+`, `shift+`) so a chord yields one stable name.

## 6. The shared engine — one stylesheet, two renderers

The Phase 7 success criterion is that the *same* selector/cascade engine drives both `Format-Styled` (inline, Spectre) and `Show-Processes` (full-screen, Terminal.Gui). It does: `show-processes.css` uses the identical `Process` / `Process[Status=…]` / `Process.high-cpu` rules as `procs.css`, adding only:

- a `Process:focused` rule (the full-screen focus cursor), and
- `command:` bindings on the `Table` container (live navigation).

Nothing in `Strata.Core`, `Strata.Css`, `Strata.Properties.Styling`, or `Strata.Interaction` is projection-specific. The projection is the only layer that knows about `View`.

## 7. AOT / trim exception

The rest of the Strata engine (`Strata.Core`, `Strata.Css`, `Strata.Layout.Yoga`, `Strata.Render.Spectre`) is AOT- and trim-compatible. **`Strata.Render.TerminalGui` is the documented exception.** Terminal.Gui v2 pulls in `System.IO.Abstractions`, `Microsoft.Extensions.Configuration` and `System.Text.Json` reflection paths that are not trim/AOT clean, so the package sets `IsAotCompatible=false` / `IsTrimmable=false`. Hosts that need AOT use the Spectre projection; the full-screen projection runs JIT.

## 8. Version pin and security note

- **Terminal.Gui** is pinned to `2.6.0`, the latest stable v2 on nuget.org (MIT). Before 0.1.0-alpha.6 it was the `2.0.0-prealpha.216` build.
- Terminal.Gui 2.6 ships a `net10.0` build only, so `Strata.Render.TerminalGui` and `Strata.Dsl.TerminalGui` target `net10.0` only (the rest of Strata keeps `net8.0;net10.0`). A PowerShell host that loads them needs PowerShell 7.6+.
- It pulls `Microsoft.Extensions.*` 11.0.0, so the central `Microsoft.Extensions.DependencyInjection.Abstractions` pin is 11.0.0 (a central pin below a dependency's minimum is a restore error under transitive pinning), and `System.Text.Json` 11.0.0 through `Microsoft.Extensions.Configuration.Json`. The old `System.Text.Json 8.0.5` pin (advisory **GHSA-8g4q-xg66-9fp4** in the prealpha's 8.0.4) is gone.
- It needs `Wcwidth` ≥ 5.0.2, which `Strata.Layout.Yoga` also uses for `CellText`, so the `Wcwidth` pin is 5.0.2: one copy in the graph.

### Terminal.Gui 2.x API in use

The projection and hosts use the instance application model: `Application.Create().Init()` returns an `IApplication`; `app.Run(window)` runs a `Window` (a `Runnable`), `app.RequestStop(...)`, `app.Invoke(...)`, and `app.Dispose()` restores the terminal. `TerminalSignalGuard.Install(app)` stops that app's loop. Views carry a `Scheme` (`SetScheme` / `GetScheme`) instead of a `ColorScheme`, subviews are `SubViews`, z-order uses `MoveSubViewToEnd`, a button raises `Accepted`, and a list raises `Accepted` on Enter (its row is `SelectedItem`). Types live in `Terminal.Gui.App`, `.ViewBase`, `.Views`, `.Drawing`, `.Input` and `.Drivers`.

## 9. What is and isn't tested

Terminal.Gui rendering needs a real terminal driver, so the tests cover the **projection mapping and reconciliation logic** and the **input-name mapping + dispatch**, not the live terminal:

- leaf → `Label`, container → `View` with one subview per child;
- view-instance preservation across re-cascade (the focus-survival guarantee);
- add / remove / in-place-update reconciliation;
- the scheme reflects the cascade; `:focused` re-styles the same view;
- key-name mapping (`key.j`, `key.ArrowDown`, `key.ctrl+c`, caps-folding, unmappable → null);
- end-to-end: a live `Key` drives `FocusController` through the dispatcher.

`View`/`Label` construction and `Add`/`Remove`/`Text`/`SetScheme`/`Dispose` all work headless (no `IApplication`), which is what makes the reconciliation tests possible. The `Show-Processes` sample's headless branch builds the view tree and exits when output is redirected, so it is safe to run in CI.
