# Strata

Selector-driven projection from a tree to a value space, with cascade resolution when multiple selectors match the same node.

A general-purpose .NET engine that subsumes:

- CSS-style styling of arbitrary object trees
- IE5-HTC-style behavior attachment
- JSONPath-driven routing over reducer state
- Schema-rule systems
- Vim-style keymap binding to nodes by predicate

The core knows nothing about styling, rendering, or HTML. It knows about trees, selectors, matches, cascade, and projection.

## Status

Alpha. Shipped: CSS selectors and cascade (specificity, inheritance, hot reload, CSS error
recovery with line:column diagnostics), the styling property set, Yoga layout, interactions,
JSONPath selectors, Spectre.Console and Terminal.Gui projections, the PSObject and JsonNode adapters,
and the PowerShell DSL (`Strata.Dsl`, `Strata.PowerShell`). See [`CHANGELOG.md`](CHANGELOG.md) and
[`docs/04-plan.md`](docs/04-plan.md).

## Install

Packages publish to NuGet under the `StandardBeagle.Strata.*` prefix as prereleases:

```bash
dotnet add package StandardBeagle.Strata.Core --prerelease
dotnet add package StandardBeagle.Strata.Css --prerelease
dotnet add package StandardBeagle.Strata.Properties.Styling --prerelease
dotnet add package StandardBeagle.Strata.Render.Spectre --prerelease
# adapters
dotnet add package StandardBeagle.Strata.Adapters.JsonNode --prerelease
dotnet add package StandardBeagle.Strata.Adapters.PSObject --prerelease
```

(The C# namespaces remain `Strata.*`; only the package IDs carry the `StandardBeagle.` prefix.)

## Documentation

User guide ([`docs/guide/`](docs/guide/README.md)):

- [Quickstart](docs/guide/quickstart.md): install, style a tree, render it (C# and PowerShell)
- [Selector reference](docs/guide/selectors.md) and [property reference](docs/guide/properties.md)
- Tutorials: [styling PowerShell output](docs/guide/tutorial-powershell.md),
  [JSON with Spectre and JSONPath](docs/guide/tutorial-json-spectre.md),
  [an interactive Terminal.Gui app](docs/guide/tutorial-terminal-gui.md)

Design documents:

- [Requirements](docs/01-requirements.md)
- [Specification](docs/02-spec.md)
- [Technical design](docs/03-tech-design.md)
- [Plan](docs/04-plan.md)
- [Benchmarks](docs/benchmarks.md): measured cascade, update, projection and layout times against the v1.0 targets
- [Interaction redesign](docs/05-interaction-redesign.md) — supersedes the Phase 5/6 behavior model

## Target framework

Libraries target `net8.0` and `net10.0` (the two Terminal.Gui packages, `net10.0` only: Terminal.Gui 2.6
ships no `net8.0` build) and are
Native AOT / trim compatible. The one exception is `[expr]` typed predicates, which use reflection and are
opt-in via `CssPredicates.Enable()`.

PowerShell: 7.4 (.NET 8) and 7.5 (.NET 9) load the `net8.0` build; 7.6+ (.NET 10) can load either. A
host on .NET 9 cannot load the `net10.0` build, so a PowerShell module that bundles Strata ships the
`net8.0` assemblies unless it requires 7.6. The `Strata.PowerShell` module does: one build runs on
PowerShell 7.4 and later (see [`src/Strata.PowerShell/README.md`](src/Strata.PowerShell/README.md)).

## License

MIT
