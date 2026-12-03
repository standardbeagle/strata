# StandardBeagle.Strata.Dsl.TerminalGui

```bash
dotnet add package StandardBeagle.Strata.Dsl.TerminalGui --prerelease
```

Interactive Terminal.Gui host behind the `Strata.PowerShell` module's `Show-StrataApp`. Runs a
full-screen app from a DSL layout + reactive store: focusable Button/TextField/List widgets,
two-way data binding, keyboard and mouse, on the Strata cascade engine. Each
store-driven repaint updates the previous cascade with the tree changes since
(`StrataCascadeTracker`) rather than recomputing the whole tree.

`net10.0` only (Terminal.Gui 2.x has no other build). From PowerShell it is `Show-StrataApp`; see
`samples/Strata.Demo.PowerShell/db-query.ps1` and the
[Strata.PowerShell README](https://github.com/standardbeagle/strata/blob/main/src/Strata.PowerShell/README.md).
