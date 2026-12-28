# Benchmarks

What a cascade, an incremental update, the Spectre projection and the Yoga layout pass cost, measured
with [BenchmarkDotNet](https://benchmarkdotnet.org/) against the v1.0 targets of
[tech-design §10.4](03-tech-design.md). Every number on this page is copied from a real run; nothing is
estimated.

## Targets

1k nodes × 100 rules, JIT (.NET 10), `DefaultJob`:

| Target (§10.4) | Before (0.1.0-alpha.6) | After | |
|---|---:|---:|---|
| Full cascade < 5 ms | 4.56 ms | **1.53 ms** | met |
| Incremental pseudo-state toggle < 100 µs, sheet with `:has()` | 3,947 µs (a full recompute) | **71.4 µs** | met |
| Incremental pseudo-state toggle < 100 µs, same sheet without `:has()` | 110.9 µs | **30.3 µs** | met |
| Allocation per cascade < 1 MB | 3.89 MB | **0.73 MB** (750.5 KB) | met |

The results are the same before and after: the update benchmarks check every update against a fresh
cascade before timing it, and the test suite's property tests (`Update` equals a fresh `Compute` on
seeded random trees, sheets and change batches, `:has()` included) and the AngleSharp differential
test pass unchanged.

## Machine and command

- **Machine:** AMD Ryzen 9 9955HX (16 cores, 32 threads), Ubuntu 26.04.1 LTS. A shared fleet
  runner: other jobs ran beside the benchmarks (the queue booked 4 cores for them), so treat small
  differences as noise; the "before" run in particular shows wide error bars.
- **Runtime:** .NET 10.0.15 (SDK 10.0.404), X64 RyuJIT x86-64-v4, BenchmarkDotNet 0.15.8, `DefaultJob`,
  `MemoryDiagnoser`.
- **Date:** 2026-12-03. "Before" is commit `3f7a91d` (the suite on the 0.1.0-alpha.6 engine); "after"
  is the change that added this page, measured before the selector fixes of the same release were merged under it.

```bash
dotnet run -c Release --project benchmarks/Strata.Benchmarks -- --filter "*"
dotnet run -c Release --project benchmarks/Strata.Benchmarks -- --filter "*Update*"      # one class
dotnet run -c Release --project benchmarks/Strata.Benchmarks -- --filter "*Cascade*" --runtimes nativeaot10.0
dotnet run -c Release --project benchmarks/Strata.Benchmarks -- --alloc-breakdown 1000   # bytes, no timing
```

The `benchmarks` workflow (Actions → benchmarks → Run workflow) runs the same suite on a GitHub runner
on demand, with a filter, job and runtimes to choose; it never runs on a push.

## Workload

`benchmarks/Strata.Benchmarks/Workload/Workload.cs`, seeded (the same seed gives the same tree and sheet):

- **Tree:** a process explorer. An `App#main` root with a header (title, buttons) and panels, each a
  header, a `Table.procs` of `Row`s (classes `odd`/`even`, some `warn`/`pinned`; attributes `status`,
  `user`, `name`; a few `:selected`) of six `Cell`s (`col` attribute, `.num` on numeric columns), each
  holding a `Label` (`.error` on a zombie's status), and a footer. 981, 9,765 and 97,605 nodes for the
  1k, 10k and 100k parameters.
- **Sheet:** 100 rules cycled from 32 selector shapes with seeded keys: type, class, id, attribute
  (`=`, `^=`, `*=`, presence), pseudo-states (`:hovered`, `:selected`, `:focused`), structural
  (`:first-child`, `:last-child`, `:nth-child()`, `:nth-of-type()`, `:first-of-type`), descendant and
  child combinators, `+` and `~`, `:not()`, `:is()`, `:where()`, and two `:has()` rules
  (`Row:has(Label.error)`, `Panel:has(Row.pinned) > Header Title`). Declarations set colors, weight,
  style, decoration, alignment and padding. With `Has = False` the two `:has()` rules are replaced by
  rules of the same shape without it.
- **Changes:** on the middle row of the tree, `:hovered` on, class `warn` toggled, attribute `status`
  changed; each invocation applies the change, updates the same prior result and undoes the change.

## Results (after)

### Full cascade

| Nodes | Mean | Allocated |
|---:|---:|---:|
| 1,000 | 1.533 ms | 750.52 KB |
| 10,000 | 25.839 ms | 17,060.9 KB |
| 100,000 | 347.894 ms | 158,565.15 KB |

### Full re-cascade against `Cascade.Update`

| Nodes | `:has()` | Full re-cascade | Pseudo-state toggle | Class toggle | Attribute change | Toggle allocates |
|---:|:---:|---:|---:|---:|---:|---:|
| 1,000 | no | 1,332.03 µs | 30.25 µs | 37.50 µs | 30.03 µs | 56.36 KB |
| 1,000 | yes | 1,513.28 µs | 71.39 µs | 78.16 µs | 70.68 µs | 96.92 KB |
| 10,000 | no | 18,183.63 µs | 77.47 µs | 84.83 µs | 74.72 µs | 304.49 KB |
| 10,000 | yes | 24,028.34 µs | 143.63 µs | 150.61 µs | 144.12 µs | 345.02 KB |
| 100,000 | no | 226,890.81 µs | 785.84 µs | 819.21 µs | 788.12 µs | 3,005.57 KB |
| 100,000 | yes | 351,880.62 µs | 837.07 µs | 849.97 µs | 829.18 µs | 3,027.34 KB |

An update re-matches only what the change can reach, but it still copies the prior result's per-node
table (O(nodes), about 30 bytes a node), so on 10k and 100k nodes the copy, not the matching, is most
of the time and nearly all of the allocation. A persistent table would remove it; it is not needed for
the 1k target.

### Spectre projection and cascade

| Nodes | Cascade | Project | Project + render to ANSI |
|---:|---:|---:|---:|
| 1,000 | 1,511.1 µs / 750.52 KB | 251.7 µs / 529.45 KB | 440.6 µs / 1,339.45 KB |
| 10,000 | 23,956.9 µs / 17,061.77 KB | 3,285.5 µs / 5,291.48 KB | 8,717.1 µs / 13,336 KB |

### Yoga layout of a table

One bordered panel holding a flex-column table of `Rows` flex-row rows of six cells (fixed-width numeric
columns, the name column taking the free width), each label measured by the text the projection draws,
in a 120-column area.

| Rows | Cascade | Layout | Layout + project + render |
|---:|---:|---:|---:|
| 100 | 242.6 µs / 232.16 KB | 5,826.4 µs / 16,676.54 KB | 7,118.2 µs / 20,080.43 KB |
| 1,000 | 3,296.6 µs / 2,170.59 KB | 120,608.0 µs / 165,528.47 KB | 149,244.9 µs / 201,104.64 KB |

Layout, not the cascade, is the expensive pass: about 24× a cascade of the same tree, and about 165 KB
allocated per row. §10.4 sets no layout target; it is the next place to look.

## Before

The same suite on the 0.1.0-alpha.6 engine (commit `3f7a91d`, same machine, same day):

| Benchmark | 1k | 10k | 100k |
|---|---:|---:|---:|
| Full cascade | 4.562 ms / 3.89 MB | 142.880 ms / 43.42 MB | 1,046.484 ms / 421.1 MB |
| Pseudo-state toggle, no `:has()` | 110.90 µs / 167.71 KB | 324.73 µs / 423.34 KB | 1,249.32 µs / 3,135.98 KB |
| Pseudo-state toggle, `:has()` | 3,947.33 µs / 3,981.97 KB | 81,568.96 µs / 44,468.6 KB | 609,603.92 µs / 431,202.2 KB |
| Spectre project (1k / 10k) | 350.6 µs | 12,830.2 µs | |
| Layout (100 / 1,000 rows) | 8,069.0 µs / 16.31 MB | 236,580.7 µs / 161.65 MB | |

With a `:has()` rule in the sheet every update was a full recompute.

## What changed

- **`:has()` is bounded.** A `:has()` whose argument reads only its anchor's descendants (`:has(x)`,
  `:has(> x)`) or later siblings (`:has(+ x)`, `:has(~ x)`) reports `SelectorReach.Descendants` or
  `SelectorReach.FollowingSiblings` instead of `Unbounded`. A class, pseudo-state or attribute change
  then recomputes the changed node's ancestors (or earlier siblings) and follows only the dependency
  paths whose source compound holds a `:has()` (`SelectorPath.SourceReadsBelow`). An insertion or
  removal under such a sheet still recomputes the tree. On the 1k tree a `:hovered` toggle re-matches
  243 candidate rules instead of 16,050.
- **Paths start at fewer nodes.** A dependency path starts only at a node with its source compound's id
  and classes (a class the batch toggles counts as present), not at every node of its kind.
- **Less allocation per node.** A node's result is two exact-size arrays (matched rules, winning
  declarations) instead of a list and a dictionary, and nodes matching the same rules in the same order
  share them. The walk reuses its work lists and, on a full cascade, uses the result table as its
  visited set.
- **Query tables are reused.** `TreeQueryScope` keeps the last closed scope's tables (capacity capped at
  8,192 entries) for the thread's next query, instead of regrowing them from empty on every cascade:
  that regrowth was most of what remained.
- `CssSelector.Summary` is cached until its `PseudoClassRegistry` changes (every update asks each rule).

`--alloc-breakdown 1000` after the changes: an empty-sheet cascade (walk and table) 164,184 bytes; the
100-rule cascade 772,632 bytes, of which 276,808 inside 16,050 `Matches` calls; the `:hovered` update
99,760 bytes.

## Regression tests

`tests/Strata.Css.Tests/CascadeBudgetTests.cs` runs the same workload with deterministic counts, never
wall-clock time: a 1k × 100 cascade allocates under 1 MB on its thread
(`GC.GetAllocatedBytesForCurrentThread`), and a `:hovered` toggle, with and without `:has()`, re-matches
under a tenth of a full cascade's `Matches` calls and allocates under 200 KB.
