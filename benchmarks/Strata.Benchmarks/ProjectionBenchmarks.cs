using BenchmarkDotNet.Attributes;
using Spectre.Console;
using Spectre.Console.Rendering;
using Strata.Core;
using Strata.Render.Spectre;

namespace Strata.Benchmarks;

/// <summary>The Spectre projection next to the cascade it reads: cascading the tree, projecting the
/// cascade into a renderable, and projecting and rendering it to ANSI text.</summary>
[MemoryDiagnoser]
public class ProjectionBenchmarks
{
    private Cascade _engine = null!;
    private IStylesheet _sheet = null!;
    private BenchNode _root = null!;
    private ICascadeResult _cascade = null!;
    private SpectreProjection _projection = null!;

    [Params(1_000, 10_000)]
    public int Nodes { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        var registry = Workload.Registry();
        _sheet = Workload.Sheet(registry);
        _root = Workload.Tree(Nodes);
        _engine = new Cascade(registry);
        _cascade = _engine.Compute(_root, _sheet);
        _projection = new SpectreProjection { TextSelector = n => ((BenchNode)n).Text };
    }

    [Benchmark(Baseline = true)]
    public ICascadeResult Cascade() => _engine.Compute(_root, _sheet);

    [Benchmark]
    public IRenderable Project() => _projection.Project(_root, _cascade);

    [Benchmark]
    public int ProjectAndRender() => Render.ToAnsi(_projection.Project(_root, _cascade), 160);
}

internal static class Render
{
    /// <summary>Render to an in-memory true-color ANSI console; returns the characters written.</summary>
    public static int ToAnsi(IRenderable renderable, int width)
    {
        using var writer = new StringWriter();
        var console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.Yes,
            ColorSystem = ColorSystemSupport.TrueColor,
            Interactive = InteractionSupport.No,
            Out = new AnsiConsoleOutput(writer),
        });
        console.Profile.Width = width;
        console.Write(renderable);
        return writer.GetStringBuilder().Length;
    }
}
