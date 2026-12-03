using System.Diagnostics.CodeAnalysis;

namespace Strata.Core;

/// <summary>
/// Thread-unsafe (single-threaded per cascade per NFR-6) registry of property descriptors,
/// keyed by case-sensitive property name. Later <see cref="Register"/> calls overwrite earlier
/// ones — callers are responsible for warning on conflicts.
/// </summary>
/// <remarks>Concurrent reads are safe once registration is finished; a <see cref="Register"/> call
/// must not overlap any other call.</remarks>
public sealed class PropertyRegistry : IPropertyRegistry
{
    private readonly Dictionary<string, IPropertyDescriptor> _byName = new(StringComparer.Ordinal);

    /// <inheritdoc/>
    /// <exception cref="ArgumentNullException"><paramref name="descriptor"/> is <see langword="null"/>.</exception>
    public void Register(IPropertyDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        _byName[descriptor.Name] = descriptor;
    }

    /// <inheritdoc/>
    /// <exception cref="ArgumentNullException"><paramref name="name"/> is <see langword="null"/>.</exception>
    public bool TryGet(string name, [NotNullWhen(true)] out IPropertyDescriptor? descriptor)
    {
        ArgumentNullException.ThrowIfNull(name);
        return _byName.TryGetValue(name, out descriptor);
    }

    /// <inheritdoc/>
    public IEnumerable<IPropertyDescriptor> All => _byName.Values;
}
