using System.Globalization;
using System.Text.Json.Nodes;

namespace Strata.Dsl;

/// <summary>
/// The reactive state store for a live Strata app. Holds state as a <see cref="JsonObject"/> so
/// JSONPath bindings resolve against it, and raises <see cref="Changed"/> after every mutation so
/// the live host can re-render. Mutations address state by a dotted path (<c>$.a.b</c>);
/// intermediate objects are created on demand.
/// </summary>
/// <remarks>Not thread-safe. <see cref="Changed"/> is raised synchronously on the thread that
/// mutated the store, so a subscribed host renders on that thread: mutate from one thread (the
/// author's loop or the UI thread), not from several at once.</remarks>
public sealed class StrataStore
{
    /// <summary>The current state document. Bindings read from this via JSONPath. Changing it
    /// directly raises no <see cref="Changed"/>; use <see cref="Set"/> and <see cref="Append"/>.</summary>
    public JsonObject State { get; }

    private int _batchDepth;
    private bool _pending;

    /// <summary>
    /// Raised after a <see cref="Set"/> or <see cref="Append"/> that changed the state — not after a
    /// <see cref="Set"/> to the value already there — and inside a <see cref="Batch"/> once, when it
    /// ends.
    /// </summary>
    public event EventHandler? Changed;

    /// <summary>Create a store over an existing state object.</summary>
    /// <param name="state">The state document; the store uses it directly, not a copy.</param>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> is <see langword="null"/>.</exception>
    public StrataStore(JsonObject state)
    {
        State = state ?? throw new ArgumentNullException(nameof(state));
    }

    /// <summary>Create a store from a JSON object string (the PowerShell surface passes a hashtable as JSON).</summary>
    /// <param name="json">JSON text whose root is an object.</param>
    /// <returns>A store over the parsed object.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="json"/> is <see langword="null"/>.</exception>
    /// <exception cref="FormatException">The root is not a JSON object.</exception>
    /// <exception cref="System.Text.Json.JsonException"><paramref name="json"/> is not valid JSON.</exception>
    public static StrataStore FromJson(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (JsonNode.Parse(json) is not JsonObject obj)
        {
            throw new FormatException("Strata store initial state must be a JSON object.");
        }

        return new StrataStore(obj);
    }

    /// <summary>Set the value at <paramref name="path"/>, creating intermediate objects as needed
    /// (a non-object value on the way is replaced by an object). Raises <see cref="Changed"/> unless
    /// the value is already there.</summary>
    /// <param name="path">A dotted path such as <c>$.a.b</c>; the leading <c>$</c> or <c>$.</c> is optional.</param>
    /// <param name="value">The value, converted to JSON: numbers, strings, booleans as themselves; dates
    /// as ISO 8601 text; dictionaries as objects and other sequences as arrays; anything else as its
    /// text. A <see cref="JsonNode"/> that already has a parent is copied.</param>
    /// <exception cref="ArgumentException"><paramref name="path"/> is <see langword="null"/>, empty or
    /// whitespace, or has more than <see cref="MaxValueDepth"/> segments; or <paramref name="value"/>
    /// contains itself or nests deeper than <see cref="MaxValueDepth"/> (the store is unchanged).</exception>
    /// <exception cref="FormatException"><paramref name="path"/> names no property (e.g. <c>$</c>).</exception>
    public void Set(string path, object? value)
    {
        var node = ToNode(value);
        var (parent, key) = Navigate(path, create: true);
        if (parent.TryGetPropertyValue(key, out var existing) && JsonNode.DeepEquals(existing, node))
        {
            // Same value: nothing to redraw. A sampling loop that writes an unchanged reading every
            // tick must not repaint the dashboard every tick.
            return;
        }

        parent[key] = node;
        OnChanged();
    }

    /// <summary>
    /// Group several mutations into one <see cref="Changed"/>: raised once when the outermost batch
    /// is disposed, and only if something changed. A live host then draws one frame per sample
    /// instead of one per field (and never a frame with half the sample applied).
    /// </summary>
    /// <example><code>
    /// using (store.Batch())
    /// {
    ///     store.Append("$.history", ms, cap: 40);
    ///     store.Set("$.latency", ms);
    /// }
    /// </code></example>
    /// <returns>A scope that ends the batch when disposed (a second dispose does nothing).</returns>
    public IDisposable Batch()
    {
        _batchDepth++;
        return new BatchScope(this);
    }

    private void EndBatch()
    {
        if (--_batchDepth == 0 && _pending)
        {
            _pending = false;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private sealed class BatchScope(StrataStore store) : IDisposable
    {
        private StrataStore? _store = store;

        public void Dispose()
        {
            // Idempotent: a second Dispose must not end an enclosing batch.
            _store?.EndBatch();
            _store = null;
        }
    }

    /// <summary>
    /// Append <paramref name="value"/> to the array at <paramref name="path"/> (creating the array
    /// if absent). When <paramref name="cap"/> &gt; 0 and the array exceeds it, the oldest entries
    /// are dropped from the front so a scrolling-history window stays bounded. A non-array value at
    /// <paramref name="path"/> is replaced by a new array. Always raises <see cref="Changed"/>.
    /// </summary>
    /// <param name="path">A dotted path such as <c>$.history</c>.</param>
    /// <param name="value">The value to append, converted to JSON as <see cref="Set"/> does.</param>
    /// <param name="cap">The most entries to keep, or 0 (the default) for no limit.</param>
    /// <exception cref="ArgumentException"><paramref name="path"/> is <see langword="null"/>, empty or
    /// whitespace, or has more than <see cref="MaxValueDepth"/> segments; or <paramref name="value"/>
    /// contains itself or nests deeper than <see cref="MaxValueDepth"/> (the store is unchanged).</exception>
    /// <exception cref="FormatException"><paramref name="path"/> names no property (e.g. <c>$</c>).</exception>
    public void Append(string path, object? value, int cap = 0)
    {
        var node = ToNode(value);
        var (parent, key) = Navigate(path, create: true);
        if (parent[key] is not JsonArray array)
        {
            array = new JsonArray();
            parent[key] = array;
        }

        array.Add(node);

        if (cap > 0)
        {
            while (array.Count > cap)
            {
                array.RemoveAt(0);
            }
        }

        OnChanged();
    }

    private void OnChanged()
    {
        if (_batchDepth > 0)
        {
            _pending = true;
            return;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Walk a dotted path to the parent object of the final key. <c>$.a.b</c> returns the object
    /// at <c>$.a</c> and the key <c>b</c>. A leading <c>$</c> or <c>$.</c> is optional.
    /// </summary>
    private (JsonObject Parent, string Key) Navigate(string path, bool create)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var trimmed = path.TrimStart('$', '.');
        var segments = trimmed.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
        {
            throw new FormatException($"Store path '{path}' addresses no property.");
        }

        if (segments.Length > MaxValueDepth)
        {
            // Building the objects would nest the store as deep as the path, and
            // System.Text.Json walks a node's parents recursively.
            throw new ArgumentException($"The store path has more than {MaxValueDepth} segments.", nameof(path));
        }

        var current = State;
        for (var i = 0; i < segments.Length - 1; i++)
        {
            var segment = segments[i];
            if (current[segment] is JsonObject next)
            {
                current = next;
            }
            else if (create)
            {
                var created = new JsonObject();
                current[segment] = created;
                current = created;
            }
            else
            {
                throw new KeyNotFoundException($"Store path '{path}' segment '{segment}' is not an object.");
            }
        }

        return (current, segments[^1]);
    }

    /// <summary>
    /// How deeply a value given to <see cref="Set"/> or <see cref="Append"/> may nest
    /// dictionaries and sequences, and how many segments its path may have. Converting
    /// recurses once per level, and a stack overflow cannot be caught.
    /// </summary>
    public const int MaxValueDepth = 64;

    /// <summary>
    /// A .NET value as JSON: numbers, strings and booleans as themselves; a date as its ISO 8601
    /// text; a dictionary as an object and any other sequence as an array (recursively); anything
    /// else as its text. A <see cref="JsonNode"/> already in a document is copied, not moved.
    /// </summary>
    /// <exception cref="ArgumentException">The value contains itself (a hashtable holding
    /// itself, a list in its own element), or nests deeper than <see cref="MaxValueDepth"/>.</exception>
    private static JsonNode? ToNode(object? value)
        => ToNode(value, new HashSet<object>(ReferenceEqualityComparer.Instance), 0);

    private static JsonNode? ToNode(object? value, HashSet<object> path, int depth)
    {
        if (value is System.Collections.IEnumerable and not string and not JsonNode)
        {
            if (depth >= MaxValueDepth)
            {
                throw new ArgumentException($"The value nests dictionaries and sequences more than {MaxValueDepth} deep.", nameof(value));
            }

            if (!path.Add(value))
            {
                throw new ArgumentException("The value contains itself (a cycle), which JSON cannot represent.", nameof(value));
            }

            try
            {
                return value is System.Collections.IDictionary dictionary
                    ? ToObject(dictionary, path, depth + 1)
                    : ToArray((System.Collections.IEnumerable)value, path, depth + 1);
            }
            finally
            {
                path.Remove(value);
            }
        }

        return value switch
        {
            null => null,
            JsonNode node => node.Parent is null ? node : node.DeepClone(),
            string s => JsonValue.Create(s),
            bool b => JsonValue.Create(b),
            int i => JsonValue.Create(i),
            long l => JsonValue.Create(l),
            double d => JsonValue.Create(d),
            float f => JsonValue.Create((double)f),
            decimal m => JsonValue.Create((double)m),
            char c => JsonValue.Create(c.ToString()),
            Enum e => JsonValue.Create(e.ToString()),
            DateTime dt => JsonValue.Create(dt.ToString("o", CultureInfo.InvariantCulture)),
            DateTimeOffset dto => JsonValue.Create(dto.ToString("o", CultureInfo.InvariantCulture)),
            TimeSpan ts => JsonValue.Create(ts.ToString("c", CultureInfo.InvariantCulture)),
            IConvertible conv => ToNumberOrText(conv),
            _ => JsonValue.Create(value.ToString()),
        };
    }

    private static JsonObject ToObject(System.Collections.IDictionary dictionary, HashSet<object> path, int depth)
    {
        var obj = new JsonObject();
        foreach (System.Collections.DictionaryEntry entry in dictionary)
        {
            obj[Convert.ToString(entry.Key, CultureInfo.InvariantCulture) ?? string.Empty] = ToNode(entry.Value, path, depth);
        }

        return obj;
    }

    private static JsonArray ToArray(System.Collections.IEnumerable sequence, HashSet<object> path, int depth)
    {
        var array = new JsonArray();
        foreach (var item in sequence)
        {
            array.Add(ToNode(item, path, depth));
        }

        return array;
    }

    private static JsonValue ToNumberOrText(IConvertible value)
    {
        // Byte, short, uint, ulong, ... are numbers; a type whose ToDouble throws is text.
        if (value.GetTypeCode() is TypeCode.Object or TypeCode.DBNull or TypeCode.Empty or TypeCode.DateTime
            or TypeCode.Char or TypeCode.String or TypeCode.Boolean)
        {
            return JsonValue.Create(value.ToString(CultureInfo.InvariantCulture));
        }

        return JsonValue.Create(value.ToDouble(CultureInfo.InvariantCulture));
    }
}
