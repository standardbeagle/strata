# StandardBeagle.Strata.Core

The cascade engine for [Strata](https://github.com/standardbeagle/strata): registries,
primitives, specificity, and inheritance. Resolves a tree + stylesheet into a per-node
computed value space. **No third-party dependencies.**

```bash
dotnet add package StandardBeagle.Strata.Core --prerelease
```

```csharp
using Strata.Core;
using Strata.Css;
using Strata.Properties.Styling;

IPropertyRegistry registry = StylingProperties.CreateRegistry();   // or new PropertyRegistry() + your descriptors
IStylesheet stylesheet = new CssStylesheetParser(new CssSelectorLanguage(), registry)
    .Parse("Folder { color: blue; } Folder[Name^=\"src\"] { font-weight: bold; }").ThrowIfErrors();

var cascade = new Cascade(registry);
ICascadeResult result = cascade.Compute(root, stylesheet);

// Resolve a property: walks inheritance, falls back to the descriptor's initial value.
ColorValue color = result.GetComputed<ColorValue>(node, "color");
PropertyOrigin origin = result.GetOrigin(node, "color");   // Declared / Inherited / Initial

// After a pseudo-state, class or attribute change, update instead of recomputing:
ICascadeResult next = cascade.Update(result, [new TreeChange.PseudoStateChanged(node, "focused", Added: true)]);
```

The winning declaration for each property is chosen by `!important`, then specificity, then source
order. `Update` re-matches only the nodes the stylesheet's selectors say a change can affect.
Bring a selector language (`StandardBeagle.Strata.Css`) and a property set
(`StandardBeagle.Strata.Properties.Styling`) to feed it.

Documentation: the [guide](https://github.com/standardbeagle/strata/blob/main/docs/guide/README.md): [quickstart](https://github.com/standardbeagle/strata/blob/main/docs/guide/quickstart.md),
[selectors](https://github.com/standardbeagle/strata/blob/main/docs/guide/selectors.md), [properties](https://github.com/standardbeagle/strata/blob/main/docs/guide/properties.md).
