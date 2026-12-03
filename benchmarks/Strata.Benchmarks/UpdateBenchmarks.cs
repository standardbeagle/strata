using BenchmarkDotNet.Attributes;
using Strata.Core;

namespace Strata.Benchmarks;

/// <summary>
/// Full re-cascade against <see cref="Cascade.Update"/> for one change to a row in the middle of
/// the tree: a pseudo-state toggle (<c>:hovered</c>), a class toggle (<c>warn</c>) and an
/// attribute change (<c>status</c>). Each invocation applies the change, cascades, and undoes the
/// change, so every invocation updates the same prior result. <see cref="Has"/> runs the sheet with
/// its <c>:has()</c> rules, or with rules of the same shape without them.
/// </summary>
[MemoryDiagnoser]
public class UpdateBenchmarks
{
    private Cascade _engine = null!;
    private IStylesheet _sheet = null!;
    private BenchNode _root = null!;
    private BenchNode _row = null!;
    private ICascadeResult _prior = null!;
    private string _status = null!;

    [Params(1_000, 10_000, 100_000)]
    public int Nodes { get; set; }

    [Params(true, false)]
    public bool Has { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        var registry = Workload.Registry();
        _sheet = Workload.Sheet(registry, withHas: Has);
        _root = Workload.Tree(Nodes);
        _row = Workload.MiddleRow(_root);
        _row.TryGetAttribute("status", out var status);
        _status = (string)status!;
        _engine = new Cascade(registry);
        _prior = _engine.Compute(_root, _sheet);

        // An update that is fast but wrong is worth nothing: check each against a fresh cascade.
        Check("pseudo-state");
        Check("class");
        Check("attribute");
    }

    private void Check(string what)
    {
        var change = what switch
        {
            "pseudo-state" => _row.SetPseudoState("hovered", true),
            "class" => _row.SetClass("warn", !_row.Classes.Contains("warn")),
            _ => _row.SetAttribute("status", _status == "zombie" ? "running" : "zombie"),
        };
        var updated = _engine.Update(_prior, [change]);
        var fresh = _engine.Compute(_root, _sheet);
        Equivalence.Assert(fresh, updated, _root, what);
        Undo(change);
    }

    private void Undo(TreeChange change)
    {
        switch (change)
        {
            case TreeChange.PseudoStateChanged p:
                _row.SetPseudoState(p.State, !p.Added);
                break;
            case TreeChange.ClassChanged c:
                _row.SetClass(c.Class, !c.Added);
                break;
            default:
                _row.SetAttribute("status", _status);
                break;
        }
    }

    [Benchmark(Baseline = true)]
    public ICascadeResult FullRecascade()
    {
        var change = _row.SetPseudoState("hovered", true);
        var result = _engine.Compute(_root, _sheet);
        Undo(change);
        return result;
    }

    [Benchmark]
    public ICascadeResult PseudoStateToggle()
    {
        var change = _row.SetPseudoState("hovered", true);
        var result = _engine.Update(_prior, [change]);
        Undo(change);
        return result;
    }

    [Benchmark]
    public ICascadeResult ClassToggle()
    {
        var change = _row.SetClass("warn", !_row.Classes.Contains("warn"));
        var result = _engine.Update(_prior, [change]);
        Undo(change);
        return result;
    }

    [Benchmark]
    public ICascadeResult AttributeChange()
    {
        var change = _row.SetAttribute("status", _status == "zombie" ? "running" : "zombie");
        var result = _engine.Update(_prior, [change]);
        Undo(change);
        return result;
    }
}
