# StandardBeagle.Strata.Dsl

Element model and console render facade behind the `Strata.PowerShell` module.

```bash
dotnet add package StandardBeagle.Strata.Dsl --prerelease
```
`StrataElement` is a mutable `ITreeNode`; `StrataNode` is the factory the PowerShell
DSL calls; `StrataConsole.Render` reads a stylesheet, runs the Strata cascade, and
writes the styled tree to the console via the Spectre projection.

`StrataLiveHost` (behind `Start-StrataApp`) re-binds and repaints on every store change. Its first
frame runs a full cascade; later frames update it with the changes the root element recorded
(`StrataElement.TakeChanges`, driven by `StrataCascadeTracker`), so a store write that rebinds one
element re-matches that element only.

```csharp
using Strata.Dsl;

var root = StrataNode.Create("Stack", id: null, classes: ["main"], attributes: null);
root.Add(StrataNode.Create("Text", id: null, classes: ["h1"],
    attributes: new Dictionary<string, object?> { ["text"] = "Ping Monitor" }));
StrataConsole.Render(root, "monitor.css");   // cascade + Spectre, written to the console
```

Most users reach this through PowerShell: the
[PowerShell tutorial](https://github.com/standardbeagle/strata/blob/main/docs/guide/tutorial-powershell.md).
