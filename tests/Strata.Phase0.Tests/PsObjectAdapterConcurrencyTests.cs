namespace Strata.Phase0.Tests;

using System.Management.Automation;
using Strata.Adapters.PSObject;

/// <summary>
/// <see cref="PsObjectTreeAdapter"/> wraps and enumerates from several threads at once. The kind
/// hook holds every thread at a barrier, so all of them build a wrapper for the same object at the
/// same moment: the race the cache must survive happens on every run, not by chance.
/// </summary>
public sealed class PsObjectAdapterConcurrencyTests
{
    private const int Threads = 4;

    private static T[] OnThreads<T>(Func<T> body)
    {
        var results = new T[Threads];
        var errors = new Exception?[Threads];
        var threads = Enumerable.Range(0, Threads).Select(i => new Thread(() =>
        {
            try
            {
                results[i] = body();
            }
            catch (Exception ex)
            {
                errors[i] = ex;
            }
        })).ToArray();
        foreach (var t in threads)
        {
            t.Start();
        }

        foreach (var t in threads)
        {
            t.Join();
        }

        errors.Should().AllSatisfy(e => e.Should().BeNull());
        return results;
    }

    /// <summary>A kind hook that, while armed, waits until every thread is inside it.</summary>
    private sealed class RendezvousKind : IDisposable
    {
        private readonly Barrier _barrier = new(Threads);

        public bool Armed { get; set; }

        public string Kind(PSObject source)
        {
            if (Armed)
            {
                // The timeout only keeps a regression from hanging the run; nothing is measured.
                _barrier.SignalAndWait(TimeSpan.FromSeconds(30));
            }

            return "Row";
        }

        public void Dispose() => _barrier.Dispose();
    }

    [Fact]
    public void Concurrent_wraps_of_one_object_return_one_node()
    {
        using var hook = new RendezvousKind { Armed = true };
        var adapter = new PsObjectTreeAdapter(kind: hook.Kind);
        var ps = PSObject.AsPSObject(new object());

        var nodes = OnThreads(() => adapter.Wrap(ps));

        nodes.Distinct().Should().ContainSingle("every thread must see the cached wrapper");
        adapter.Wrap(ps).Should().BeSameAs(nodes[0]);
    }

    [Fact]
    public void Concurrent_child_enumerations_return_the_same_children()
    {
        using var hook = new RendezvousKind();
        var parent = PSObject.AsPSObject(new object());
        var child = PSObject.AsPSObject(new object());
        var adapter = new PsObjectTreeAdapter(
            childAccessor: p => ReferenceEquals(p, parent) ? [child, child] : [],
            kind: hook.Kind);
        var root = adapter.Wrap(parent);
        hook.Armed = true;

        // Two listings of one object are two nodes; each listing is built by every thread at once
        // (the barrier is reused for the second).
        var listings = OnThreads(() => root.Children.ToArray());
        hook.Armed = false;

        listings.Should().AllSatisfy(l => l.Should().HaveCount(2));
        listings.Select(l => l[0]).Distinct().Should().ContainSingle();
        listings.Select(l => l[1]).Distinct().Should().ContainSingle();
        listings[0][0].Should().NotBeSameAs(listings[0][1]);
        root.Children.Should().Equal(listings[0]);
    }
}
