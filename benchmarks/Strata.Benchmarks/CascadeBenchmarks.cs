using BenchmarkDotNet.Attributes;
using Strata.Core;

namespace Strata.Benchmarks;

/// <summary>A full cascade of the 100-rule sheet over trees of 1k, 10k and 100k nodes.</summary>
[MemoryDiagnoser]
public class CascadeBenchmarks
{
    private Cascade _engine = null!;
    private IStylesheet _sheet = null!;
    private BenchNode _root = null!;

    [Params(1_000, 10_000, 100_000)]
    public int Nodes { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        var registry = Workload.Registry();
        _sheet = Workload.Sheet(registry);
        _root = Workload.Tree(Nodes);
        _engine = new Cascade(registry);
        _engine.Compute(_root, _sheet); // builds the sheet's rule index, cached per stylesheet
        Console.WriteLine($"// tree: {_root.DescendantsAndSelf().Count()} nodes, sheet: {_sheet.Rules.Count} rules");
    }

    [Benchmark]
    public ICascadeResult FullCascade() => _engine.Compute(_root, _sheet);
}
