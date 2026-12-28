using BenchmarkDotNet.Running;

// Strata benchmark suite (tech-design §10.4). Every BenchmarkDotNet argument passes through, e.g.
//   dotnet run -c Release --project benchmarks/Strata.Benchmarks -- --filter "*"
//   dotnet run -c Release --project benchmarks/Strata.Benchmarks -- --filter "*Update*" --runtimes nativeaot10.0
// and --alloc-breakdown [nodes] prints where a full cascade's allocations go. See docs/benchmarks.md.
if (args.Length > 0 && args[0] == "--alloc-breakdown")
{
    Strata.Benchmarks.AllocationBreakdown.Run(args.Length > 1 ? int.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : 1_000);
    return;
}

BenchmarkSwitcher.FromAssembly(typeof(Strata.Benchmarks.CascadeBenchmarks).Assembly).Run(args);
