using System.Reactive.Subjects;

namespace Strata.Interaction;

/// <summary>
/// Default <see cref="IInputSource"/> backed by a System.Reactive <see cref="Subject{T}"/>.
/// The host calls <see cref="Push"/> as input arrives; the interaction layer subscribes to
/// <see cref="IInputSource.Events"/>.
/// </summary>
/// <remarks>Subscribers run synchronously on the thread that calls <see cref="Push"/>. Push from
/// one thread at a time (the host's input or UI thread): Rx subjects do not serialize concurrent
/// <c>OnNext</c> calls.</remarks>
public sealed class InputSource : IInputSource, IDisposable
{
    private readonly Subject<HostEvent> _subject = new();

    /// <inheritdoc/>
    public IObservable<HostEvent> Events => _subject;

    /// <summary>Publish an event to all active subscribers, synchronously, before returning.</summary>
    /// <param name="hostEvent">The event to publish.</param>
    /// <exception cref="ArgumentNullException"><paramref name="hostEvent"/> is <see langword="null"/>.</exception>
    /// <exception cref="ObjectDisposedException">The source has been disposed.</exception>
    public void Push(HostEvent hostEvent)
    {
        ArgumentNullException.ThrowIfNull(hostEvent);
        _subject.OnNext(hostEvent);
    }

    /// <summary>Complete the stream (subscribers get <c>OnCompleted</c>) and release them. Call once.</summary>
    public void Dispose()
    {
        _subject.OnCompleted();
        _subject.Dispose();
    }
}
