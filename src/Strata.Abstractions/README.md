# StandardBeagle.Strata.Abstractions

The interface layer of [Strata](https://github.com/standardbeagle/strata) — a selector-driven
projection engine that resolves a tree into a value space with CSS-style cascade. This package
is interfaces only, with **no third-party dependencies**.

```bash
dotnet add package StandardBeagle.Strata.Abstractions --prerelease
```

It defines the contracts every other Strata package builds on:

- `ITreeNode` / `ITreeAdapter<TSource>` — wrap any source object (PSObject, JsonNode, an AST) as an addressable tree.
- `ISelector` / `ISelectorLanguage` — match nodes; `Specificity` for cascade ordering.
- `IRule` / `IStylesheet`, `IPropertyDescriptor` / `IPropertyValue` — declarations and the property system.
- `ICascade` / `ICascadeResult` and `IProjection<TOutput>` — compute and render computed values.

```csharp
using Strata;

// Expose your own type as a Strata tree by implementing ITreeNode. Return the same node instance
// for the same object every time: the cascade and the projections key their state on node identity.
public sealed class FolderNode : ITreeNode
{
    private readonly List<FolderNode> _children = new();

    public FolderNode(string name, FolderNode? parent = null)
    {
        Name = name;
        Parent = parent;
        parent?._children.Add(this);
    }

    public string Name { get; }
    public string Kind => "Folder";                          // CSS type selector: Folder
    public string? Id => Name;                               // #name
    public IReadOnlySet<string> Classes { get; } = new HashSet<string>();        // .class
    public IReadOnlySet<string> PseudoStates { get; } = new HashSet<string>();   // :focused, ...
    public ITreeNode? Parent { get; }
    public IEnumerable<ITreeNode> Children => _children;
    public object? Underlying => this;

    public bool TryGetAttribute(string name, out object? value)  // [Name^="src"]
    {
        value = name == "Name" ? Name : null;
        return value is not null;
    }
}
```

Reference the contracts here; pull in `StandardBeagle.Strata.Core` for the cascade engine.

Documentation: the [guide](https://github.com/standardbeagle/strata/blob/main/docs/guide/README.md) (start with the [quickstart](https://github.com/standardbeagle/strata/blob/main/docs/guide/quickstart.md)); the
[specification](https://github.com/standardbeagle/strata/blob/main/docs/02-spec.md) defines every contract.
