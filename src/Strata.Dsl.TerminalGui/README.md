# Strata.Dsl.TerminalGui

Interactive Terminal.Gui host behind the `Strata.PowerShell` module's `Show-StrataApp`. Runs a
full-screen app from a DSL layout + reactive store: focusable Button/TextField/List widgets,
two-way data binding, keyboard and mouse, on the Strata cascade engine. Each
store-driven repaint updates the previous cascade with the tree changes since
(`StrataCascadeTracker`) rather than recomputing the whole tree.
