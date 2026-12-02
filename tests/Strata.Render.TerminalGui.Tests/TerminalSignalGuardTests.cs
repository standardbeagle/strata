using System.Runtime.InteropServices;

namespace Strata.Render.TerminalGui.Tests;

public sealed class TerminalSignalGuardTests
{
    [Fact]
    public void First_stop_signal_is_caught_and_requests_a_stop_and_a_second_is_left_alone()
    {
        var handlers = new Dictionary<PosixSignal, Action<PosixSignalContext>>();
        var disposed = 0;
        var stops = 0;

        var guard = TerminalSignalGuard.Install(
            () => stops++,
            (signal, handler) =>
            {
                handlers[signal] = handler;
                return new Disposer(() => disposed++);
            });

        handlers.Keys.Should().BeEquivalentTo(
            new[] { PosixSignal.SIGINT, PosixSignal.SIGTERM, PosixSignal.SIGHUP, PosixSignal.SIGQUIT });

        var first = new PosixSignalContext(PosixSignal.SIGTERM);
        handlers[PosixSignal.SIGTERM](first);
        first.Cancel.Should().BeTrue("the loop must get the chance to restore the terminal");
        stops.Should().Be(1);

        // A second signal (the app did not stop) keeps its default action: the process ends.
        var second = new PosixSignalContext(PosixSignal.SIGINT);
        handlers[PosixSignal.SIGINT](second);
        second.Cancel.Should().BeFalse();
        stops.Should().Be(1);

        guard.Dispose();
        disposed.Should().Be(4);
    }

    [Fact]
    public void A_signal_the_platform_lacks_is_skipped()
    {
        var registered = new List<PosixSignal>();

        using var guard = TerminalSignalGuard.Install(
            () => { },
            (signal, _) =>
            {
                if (signal == PosixSignal.SIGQUIT)
                {
                    throw new PlatformNotSupportedException();
                }

                registered.Add(signal);
                return new Disposer(() => { });
            });

        registered.Should().HaveCount(3);
    }

    private sealed class Disposer(Action onDispose) : IDisposable
    {
        public void Dispose() => onDispose();
    }
}
