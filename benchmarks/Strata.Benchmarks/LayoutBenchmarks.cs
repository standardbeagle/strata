using BenchmarkDotNet.Attributes;
using Strata.Core;
using Strata.Css;
using Strata.Layout.Yoga;
using Strata.Render.Spectre;

namespace Strata.Benchmarks;

/// <summary>
/// The Yoga layout pass over a realistic table: one bordered panel with a header, a flex-column
/// table of <see cref="Rows"/> flex-row rows of six cells (fixed-width numeric columns, the name
/// column taking the free width), each cell's label measured by the text the projection draws.
/// </summary>
[MemoryDiagnoser]
public class LayoutBenchmarks
{
    private Cascade _engine = null!;
    private IStylesheet _sheet = null!;
    private BenchNode _root = null!;
    private ICascadeResult _cascade = null!;
    private SpectreProjection _projection = null!;
    private Size _available;

    [Params(100, 1_000)]
    public int Rows { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        var registry = Workload.Registry();
        _sheet = new CssStylesheetParser(new CssSelectorLanguage(), registry).Parse(Workload.TableLayoutCss).ThrowIfErrors();
        _root = Workload.Tree((Rows * 13) + 11, panels: 1);
        _engine = new Cascade(registry);
        _cascade = _engine.Compute(_root, _sheet);
        _projection = new SpectreProjection { TextSelector = n => ((BenchNode)n).Text };
        _available = new Size(120, Rows + 10);
        var layout = _projection.ComputeLayout(_root, _cascade, _available);
        if (layout.Trivial)
        {
            throw new InvalidOperationException("The table sheet declares layout properties: the layout must not be trivial.");
        }
    }

    [Benchmark]
    public ICascadeResult Cascade() => _engine.Compute(_root, _sheet);

    [Benchmark(Baseline = true)]
    public LayoutResult Layout() => _projection.ComputeLayout(_root, _cascade, _available);

    [Benchmark]
    public int LayoutProjectAndRender()
        => Render.ToAnsi(_projection.Project(_root, _cascade, _projection.ComputeLayout(_root, _cascade, _available)), 120);
}
