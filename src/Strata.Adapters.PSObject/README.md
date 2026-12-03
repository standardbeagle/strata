# StandardBeagle.Strata.Adapters.PSObject

Wraps PowerShell `PSObject` instances as a [Strata](https://github.com/standardbeagle/strata)
tree, so cascade and projections operate over PowerShell pipeline output. Cmdlet-author
friendly: compiles against `PowerShellStandard.Library`.

```bash
dotnet add package StandardBeagle.Strata.Adapters.PSObject --prerelease
```

```csharp
using Strata.Adapters.PSObject;

var adapter = new PsObjectTreeAdapter();          // sensible defaults; all hooks optional
ITreeNode node = adapter.Wrap(psObject);

// Map properties to selector hooks (class/id/kind/pseudo-state) when you need them:
var configured = PsObjectTreeAdapter.Create(new PsObjectTreeAdapter.Options
{
    Classes = PsObjectTreeAdapter.ClassesFromProperty("Status"),
});
```

By default `Kind` comes from the object's type name (namespace and generic arguments stripped:
a `List[string]` is `List`) and `Id` from its `Id`/`Name` property (a getter that throws gives no
id). `ClassesFromProperty` accepts a whitespace-separated string or any array/sequence of names.
A PSObject listed twice under a parent is two nodes, each with the right `Parent` and position.
`Underlying` is the object's `BaseObject`. Typed `[expr]` predicates reflect over that CLR object
and do not see PowerShell's adapted or script properties; use attribute selectors
(`[CPU > 50]`), which read the PSObject's own members. See the
[selector reference](https://github.com/standardbeagle/strata/blob/main/docs/guide/selectors.md).
