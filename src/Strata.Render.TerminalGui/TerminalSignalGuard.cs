using System.Runtime.InteropServices;
using Terminal.Gui.App;

namespace Strata.Render.TerminalGui;

/// <summary>
/// Turns a stop request from outside (SIGINT, SIGTERM, SIGHUP, SIGQUIT; on Windows the matching
/// console control events) into an orderly exit from the Terminal.Gui loop, so the host's
/// <c>finally { app.Dispose(); }</c> runs and the terminal is restored.
/// </summary>
/// <remarks>
/// <para>Without it a full-screen app killed by a signal dies with the terminal still in the
/// alternate screen, raw mode (no echo), mouse tracking on and the cursor hidden: the shell it
/// returns to is unusable until <c>reset</c>. (Ctrl+C typed at the keyboard is not a signal here:
/// Terminal.Gui turns off ISIG and reads it as a key.)</para>
/// <para>Only the first signal is caught. If the loop does not stop, a second signal takes its
/// default action and ends the process, so an app that hangs can still be killed.</para>
/// </remarks>
public static class TerminalSignalGuard
{
    private static readonly PosixSignal[] Signals =
        [PosixSignal.SIGINT, PosixSignal.SIGTERM, PosixSignal.SIGHUP, PosixSignal.SIGQUIT];

    /// <summary>
    /// Stop <paramref name="app"/>'s running loop (<see cref="IApplication.Run(IRunnable, Func{Exception, bool})"/>)
    /// on the first stop signal, by posting <c>app.RequestStop()</c> (through <c>app.Invoke</c>) to the
    /// application's thread. Dispose the result when the loop has ended.
    /// </summary>
    /// <param name="app">The running application.</param>
    /// <returns>The signal registrations; disposing it restores each signal's default action.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="app"/> is <see langword="null"/>.</exception>
    public static IDisposable Install(IApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return Install(() => app.Invoke(() => app.RequestStop()));
    }

    /// <summary>Call <paramref name="requestStop"/> on the first stop signal and cancel that
    /// signal's default action. A signal the platform does not support is skipped.</summary>
    /// <param name="requestStop">Runs on a signal-handling thread, not the UI thread: it must
    /// marshal to the UI loop itself.</param>
    /// <returns>The signal registrations; dispose it when the loop has ended.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="requestStop"/> is <see langword="null"/>.</exception>
    public static IDisposable Install(Action requestStop)
        => Install(requestStop, PosixSignalRegistration.Create);

    internal static IDisposable Install(
        Action requestStop,
        Func<PosixSignal, Action<PosixSignalContext>, IDisposable> register)
    {
        ArgumentNullException.ThrowIfNull(requestStop);
        ArgumentNullException.ThrowIfNull(register);

        var caught = 0;
        void OnSignal(PosixSignalContext context)
        {
            if (Interlocked.Exchange(ref caught, 1) == 0)
            {
                context.Cancel = true;
                requestStop();
            }
        }

        var registrations = new List<IDisposable>(Signals.Length);
        foreach (var signal in Signals)
        {
            try
            {
                registrations.Add(register(signal, OnSignal));
            }
            catch (PlatformNotSupportedException)
            {
                // Not every signal exists on every platform; guard the ones that do.
            }
        }

        return new Registrations(registrations);
    }

    private sealed class Registrations(List<IDisposable> registrations) : IDisposable
    {
        public void Dispose()
        {
            foreach (var registration in registrations)
            {
                registration.Dispose();
            }

            registrations.Clear();
        }
    }
}
