using System.Collections.Concurrent;

namespace Strata.Interaction;

/// <summary>
/// The sample command handlers, replacing the original sample behaviors
/// (see <c>docs/05-interaction-redesign.md</c>): a focus-navigation keymap (the <c>Highlight</c>
/// behavior's role), a kill-with-confirmation command (<c>KillProcessConfirm</c>), and a
/// sparkline sampler (<c>ResourceMeter</c>). Handlers are pure functions of
/// <see cref="CommandContext"/>; per-node state lives in caller-owned closures.
/// </summary>
public static class SampleCommands
{
    /// <summary>The <c>navigate-down</c> / <c>navigate-up</c> command names.</summary>
    public const string NavigateDown = "navigate-down";

    /// <inheritdoc cref="NavigateDown"/>
    public const string NavigateUp = "navigate-up";

    /// <summary>The <c>kill</c> command name.</summary>
    public const string Kill = "kill";

    /// <summary>The <c>render-sparkline</c> command name.</summary>
    public const string RenderSparkline = "render-sparkline";

    /// <summary>
    /// Register a focus-navigation keymap. The <paramref name="focus"/> controller is invoked with
    /// <c>+1</c> for <see cref="NavigateDown"/> and <c>-1</c> for <see cref="NavigateUp"/>; the host
    /// owns where focus actually moves (this is the <c>Highlight</c>-equivalent role: navigation
    /// drives the <c>:focused</c> pseudo-state on the node the host moves to).
    /// </summary>
    /// <param name="registry">The registry to add <see cref="NavigateDown"/> and <see cref="NavigateUp"/> to.</param>
    /// <param name="focus">Called with the direction to move.</param>
    /// <exception cref="ArgumentNullException"><paramref name="registry"/> or <paramref name="focus"/>
    /// is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">A command name this method registers already
    /// has a handler in <paramref name="registry"/> (with <see cref="CommandRegistry"/>).</exception>
    public static void RegisterNavigation(ICommandRegistry registry, Action<int> focus)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(focus);

        registry.Register(NavigateDown, _ => focus(+1));
        registry.Register(NavigateUp, _ => focus(-1));
    }

    /// <summary>
    /// Register a focus-navigation keymap bound directly to a <see cref="FocusController"/>:
    /// <see cref="NavigateDown"/> moves focus to the next node, <see cref="NavigateUp"/> to the
    /// previous. This is the redesign's intended wiring — navigation commands drive the controller
    /// that owns the <c>:focused</c> pseudo-state.
    /// </summary>
    /// <param name="registry">The registry to add <see cref="NavigateDown"/> and <see cref="NavigateUp"/> to.</param>
    /// <param name="focus">The controller the commands move.</param>
    /// <exception cref="ArgumentNullException"><paramref name="registry"/> or <paramref name="focus"/>
    /// is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">A command name this method registers already
    /// has a handler in <paramref name="registry"/> (with <see cref="CommandRegistry"/>).</exception>
    public static void RegisterNavigation(ICommandRegistry registry, FocusController focus)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(focus);

        registry.Register(NavigateDown, _ => focus.MoveNext());
        registry.Register(NavigateUp, _ => focus.MovePrevious());
    }

    /// <summary>
    /// Register the <see cref="Kill"/> command. The handler asks <paramref name="confirm"/> before
    /// invoking <paramref name="kill"/> — the <c>KillProcessConfirm</c>-equivalent: a confirmation
    /// gate guards a destructive action on the firing node.
    /// </summary>
    /// <param name="registry">The registry to add <see cref="Kill"/> to.</param>
    /// <param name="confirm">Asked with the firing node; <see langword="false"/> cancels.</param>
    /// <param name="kill">Run with the firing node once confirmed.</param>
    /// <exception cref="ArgumentNullException">An argument is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">A command name this method registers already
    /// has a handler in <paramref name="registry"/> (with <see cref="CommandRegistry"/>).</exception>
    public static void RegisterKill(
        ICommandRegistry registry,
        Func<ITreeNode, bool> confirm,
        Action<ITreeNode> kill)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(confirm);
        ArgumentNullException.ThrowIfNull(kill);

        registry.Register(Kill, ctx =>
        {
            if (confirm(ctx.Node))
            {
                kill(ctx.Node);
            }
        });
    }

    /// <summary>
    /// Register the <see cref="RenderSparkline"/> command and return the per-node sample buffers it
    /// fills. The <c>ResourceMeter</c>-equivalent: on each firing it reads the
    /// <paramref name="attribute"/> (e.g. <c>Cpu</c>) off the node and appends it to that node's
    /// ring buffer, which a projection later reads to draw the sparkline glyph. A missing
    /// attribute, or one that is not a <see cref="double"/>, <see cref="float"/>, <see cref="int"/>
    /// or <see cref="long"/>, adds nothing.
    /// </summary>
    /// <param name="registry">The registry to add <see cref="RenderSparkline"/> to.</param>
    /// <param name="attribute">The attribute to sample (as <see cref="ITreeNode.TryGetAttribute"/> reads it).</param>
    /// <param name="capacity">How many samples each node's buffer keeps.</param>
    /// <returns>A live map from node to its buffer, filled as the command fires; safe to read from
    /// another thread, though a buffer itself is not.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="registry"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="attribute"/> is <see langword="null"/> or empty.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is not positive.</exception>
    /// <exception cref="InvalidOperationException">A command name this method registers already
    /// has a handler in <paramref name="registry"/> (with <see cref="CommandRegistry"/>).</exception>
    public static IReadOnlyDictionary<ITreeNode, SparklineBuffer> RegisterSparkline(
        ICommandRegistry registry,
        string attribute,
        int capacity = 60)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentException.ThrowIfNullOrEmpty(attribute);
        if (capacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), "Capacity must be positive.");
        }

        var buffers = new ConcurrentDictionary<ITreeNode, SparklineBuffer>();

        registry.Register(RenderSparkline, ctx =>
        {
            if (ctx.Node.TryGetAttribute(attribute, out var raw)
                && TryToDouble(raw, out var sample))
            {
                var buffer = buffers.GetOrAdd(ctx.Node, _ => new SparklineBuffer(capacity));
                buffer.Add(sample);
            }
        });

        return buffers;
    }

    private static bool TryToDouble(object? raw, out double value)
    {
        switch (raw)
        {
            case double d:
                value = d;
                return true;
            case int i:
                value = i;
                return true;
            case long l:
                value = l;
                return true;
            case float f:
                value = f;
                return true;
            default:
                value = 0;
                return false;
        }
    }
}

/// <summary>
/// A fixed-capacity ring buffer of <see cref="double"/> samples backing a sparkline. Oldest
/// samples are overwritten once <see cref="Capacity"/> is reached. Not thread-safe.
/// </summary>
public sealed class SparklineBuffer
{
    private readonly double[] _samples;
    private int _start;

    /// <summary>Create a buffer holding up to <paramref name="capacity"/> samples.</summary>
    /// <param name="capacity">The most samples kept.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="capacity"/> is not positive.</exception>
    public SparklineBuffer(int capacity)
    {
        if (capacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), "Capacity must be positive.");
        }

        _samples = new double[capacity];
        Capacity = capacity;
    }

    /// <summary>Maximum number of retained samples.</summary>
    public int Capacity { get; }

    /// <summary>Number of samples currently held (≤ <see cref="Capacity"/>).</summary>
    public int Count { get; private set; }

    /// <summary>Append a sample, evicting the oldest when full.</summary>
    /// <param name="sample">The value to append.</param>
    public void Add(double sample)
    {
        if (Count < Capacity)
        {
            _samples[(_start + Count) % Capacity] = sample;
            Count++;
        }
        else
        {
            _samples[_start] = sample;
            _start = (_start + 1) % Capacity;
        }
    }

    /// <summary>Copy the retained samples in oldest-to-newest order.</summary>
    /// <returns>A new array of <see cref="Count"/> samples.</returns>
    public double[] ToArray()
    {
        var result = new double[Count];
        for (var i = 0; i < Count; i++)
        {
            result[i] = _samples[(_start + i) % Capacity];
        }

        return result;
    }
}
