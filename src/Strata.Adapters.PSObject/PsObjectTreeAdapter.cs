using System.Runtime.CompilerServices;

namespace Strata.Adapters.PSObject;

/// <summary>
/// Wraps PowerShell <see cref="System.Management.Automation.PSObject"/> instances as
/// <see cref="ITreeNode"/>s.
/// </summary>
/// <remarks>
/// Identity: wrappers are cached per source <see cref="System.Management.Automation.PSObject"/>
/// via <see cref="ConditionalWeakTable{TKey,TValue}"/>, so identity semantics hold and the
/// cache does not prevent garbage collection of the underlying PSObject.
///
/// <para>Selector hooks: every PSObject derivative (kind, id, classes, pseudo-states,
/// children) is computed by a caller-supplied delegate. The defaults give a reasonable
/// flat-tree view for simple <c>Get-Process</c>-style pipelines; richer scenarios
/// (Format-Styled with custom class predicates) override the relevant hooks.</para>
///
/// <para>Thread safety: <see cref="Wrap"/> and enumerating a node's children may run on several
/// threads at once, and every thread sees the same wrapper for the same object or position. A
/// wrapper may be built twice when two threads race for it (one is kept), so the hooks can run
/// concurrently and more than once per object: they must be thread-safe and free of side
/// effects. The hooks run on the thread that wraps or enumerates.</para>
/// </remarks>
public sealed class PsObjectTreeAdapter : ITreeAdapter<global::System.Management.Automation.PSObject>
{
    /// <summary>Returns child <see cref="System.Management.Automation.PSObject"/>s of a node.</summary>
    /// <param name="parent">The object whose children are wanted.</param>
    /// <returns>The children in order. A <see langword="null"/> element is skipped, and so is an
    /// object already on the path from the root (a cycle).</returns>
    public delegate IEnumerable<global::System.Management.Automation.PSObject> ChildAccessor(
        global::System.Management.Automation.PSObject parent);

    /// <summary>Returns the <c>Kind</c> string for a wrapped PSObject.</summary>
    /// <param name="source">The object being wrapped.</param>
    /// <returns>The node's kind; must not be <see langword="null"/>.</returns>
    public delegate string KindSelector(global::System.Management.Automation.PSObject source);

    /// <summary>Returns the full type-identity chain (<c>IKindHierarchy.KindHierarchy</c>) for a wrapped PSObject.</summary>
    /// <param name="source">The object being wrapped.</param>
    /// <returns>The type names, most-derived first; may be empty.</returns>
    public delegate IReadOnlyList<string> KindHierarchySelector(global::System.Management.Automation.PSObject source);

    /// <summary>Returns the optional <c>Id</c> string for a wrapped PSObject.</summary>
    /// <param name="source">The object being wrapped.</param>
    /// <returns>The node's id, or <see langword="null"/> for none.</returns>
    public delegate string? IdSelector(global::System.Management.Automation.PSObject source);

    /// <summary>Returns the class labels for a wrapped PSObject.</summary>
    /// <param name="source">The object being wrapped.</param>
    /// <returns>The class names (compared ordinally; duplicates collapse), or <see langword="null"/>
    /// for none.</returns>
    public delegate IEnumerable<string> ClassSelector(global::System.Management.Automation.PSObject source);

    /// <summary>Returns the active pseudo-states for a wrapped PSObject.</summary>
    /// <param name="source">The object being wrapped.</param>
    /// <returns>The pseudo-state names (compared ordinally), or <see langword="null"/> for none.</returns>
    public delegate IEnumerable<string> PseudoStateSelector(global::System.Management.Automation.PSObject source);

    private readonly ConditionalWeakTable<global::System.Management.Automation.PSObject, PsObjectNode> _cache = new();
    private readonly ChildAccessor _childAccessor;
    private readonly KindSelector _kind;
    private readonly KindHierarchySelector _kindHierarchy;
    private readonly IdSelector _id;
    private readonly ClassSelector _classes;
    private readonly PseudoStateSelector _pseudoStates;
    private readonly ConditionalWeakTable<global::System.Management.Automation.PSObject, PsObjectNode>.CreateValueCallback _createRoot;

    /// <summary>Create an adapter with the supplied selector hooks; <see langword="null"/> for any hook uses the built-in default.</summary>
    /// <param name="childAccessor">Lists a node's children; default: none (a flat list of roots).</param>
    /// <param name="kind">Gives a node's kind; default <see cref="DefaultKind"/>.</param>
    /// <param name="id">Gives a node's id; default <see cref="DefaultId"/>.</param>
    /// <param name="classes">Gives a node's classes; default: none.</param>
    /// <param name="pseudoStates">Gives a node's pseudo-states; default: none.</param>
    /// <param name="kindHierarchy">Gives a node's type chain; default <see cref="DefaultKindHierarchy"/>.</param>
    /// <remarks>Each hook runs when a node is created (once, unless two threads race to create
    /// the same node); the node keeps the results, so a later change to the object is not seen by
    /// an existing wrapper.</remarks>
    public PsObjectTreeAdapter(
        ChildAccessor? childAccessor = null,
        KindSelector? kind = null,
        IdSelector? id = null,
        ClassSelector? classes = null,
        PseudoStateSelector? pseudoStates = null,
        KindHierarchySelector? kindHierarchy = null)
    {
        _childAccessor = childAccessor ?? s_flatChildren;
        _kind = kind ?? DefaultKind;
        _kindHierarchy = kindHierarchy ?? DefaultKindHierarchy;
        _id = id ?? DefaultId;
        _classes = classes ?? s_emptyClasses;
        _pseudoStates = pseudoStates ?? s_emptyPseudoStates;
        _createRoot = source => CreateNode(source, parent: null);
    }

    /// <summary>
    /// The hooks for <see cref="Create"/>, settable by name (convenient from PowerShell). Each
    /// property left <see langword="null"/> uses the built-in default.
    /// </summary>
    public sealed class Options
    {
        /// <summary>Child accessor; default returns no children (flat list).</summary>
        public ChildAccessor? Children { get; set; }

        /// <summary>Kind selector; default is <c>TypeNames[0]</c> with namespace stripped.</summary>
        public KindSelector? Kind { get; set; }

        /// <summary>Kind-hierarchy selector; default is the full <c>TypeNames</c> chain, each namespace stripped and de-duplicated.</summary>
        public KindHierarchySelector? KindHierarchy { get; set; }

        /// <summary>Id selector; default reads <c>Id</c> then <c>Name</c> properties.</summary>
        public IdSelector? Id { get; set; }

        /// <summary>Class selector; default returns no classes.</summary>
        public ClassSelector? Classes { get; set; }

        /// <summary>Pseudo-state selector; default returns no states.</summary>
        public PseudoStateSelector? PseudoStates { get; set; }
    }

    /// <summary>Create an adapter from an <see cref="Options"/> configuration.</summary>
    /// <param name="options">The hooks; the values are read once, here.</param>
    /// <returns>A new adapter.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options"/> is <see langword="null"/>.</exception>
    public static PsObjectTreeAdapter Create(Options options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new PsObjectTreeAdapter(
            options.Children,
            options.Kind,
            options.Id,
            options.Classes,
            options.PseudoStates,
            options.KindHierarchy);
    }

    /// <inheritdoc/>
    /// <remarks>An object graph with cycles (<c>$a.Child = $b; $b.Child = $a</c>) wraps as a
    /// finite tree: a child that is already on the path from the root is not listed. The tree
    /// goes at most <see cref="MaxDepth"/> levels deep.</remarks>
    public ITreeNode Wrap(global::System.Management.Automation.PSObject source)
    {
        ArgumentNullException.ThrowIfNull(source);
        // GetValue is atomic: two threads wrapping one object get the same node (one of them may
        // build a node that is then dropped). TryGetValue followed by Add raced: the loser threw.
        return _cache.GetValue(source, _createRoot);
    }

    /// <summary>
    /// How deep a wrapped tree goes: a node this many levels below the root lists no children.
    /// Following an object graph (a linked list, a parent chain) one level per node could
    /// otherwise go as deep as the graph, and the cycle check costs a walk to the root per
    /// child, so an unbounded depth costs quadratic time.
    /// </summary>
    /// <remarks>Cycles are cut where they close (see <see cref="Wrap"/>). A graph that shares
    /// an object under several parents (a DAG) is unfolded into a tree, one node per path, which
    /// can be exponentially larger than the graph; the child accessor decides what it lists.</remarks>
    public const int MaxDepth = 1000;

    internal IEnumerable<ITreeNode> EnumerateChildren(PsObjectNode node)
    {
        if (node.Depth >= MaxDepth)
        {
            yield break;
        }

        // Children are wrapped per parent and per occurrence, not through the root-level cache:
        // the same PSObject listed twice (or under two parents) is two nodes, each with the right
        // Parent and position. Wrappers are reused across enumerations, so identity is stable.
        var seen = new Dictionary<global::System.Management.Automation.PSObject, int>(ReferenceEqualityComparer.Instance);
        foreach (var child in _childAccessor(node.Source))
        {
            // An object already on the path from the root is a cycle ($a.Child = $b; $b.Child = $a):
            // following it would never end, so the walk stops there. A DAG (one object under two
            // siblings) is not a cycle and keeps both occurrences.
            if (child is null || IsOnPath(child, node))
            {
                continue;
            }

            seen.TryGetValue(child, out var occurrence);
            seen[child] = occurrence + 1;
            yield return node.ChildWrapper(child, occurrence, () => CreateNode(child, node));
        }
    }

    private static bool IsOnPath(global::System.Management.Automation.PSObject candidate, PsObjectNode node)
    {
        var identity = IdentityOf(candidate);
        if (identity is null)
        {
            return false;
        }

        for (ITreeNode? at = node; at is PsObjectNode wrapper; at = wrapper.Parent)
        {
            if (ReferenceEquals(IdentityOf(wrapper.Source), identity))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The object whose reappearance makes a cycle: the wrapped .NET object (two PSObject wrappers
    /// of one object are the same object), but the PSObject itself for a PSCustomObject (whose
    /// <c>BaseObject</c> is one instance shared by every PSCustomObject). Strings and value types
    /// cannot form a cycle and have none.
    /// </summary>
    private static object? IdentityOf(global::System.Management.Automation.PSObject source)
    {
        var baseObject = source.BaseObject;
        return baseObject switch
        {
            null or global::System.Management.Automation.PSCustomObject => source,
            string or ValueType => null,
            _ => baseObject,
        };
    }

    private PsObjectNode CreateNode(global::System.Management.Automation.PSObject source, PsObjectNode? parent)
        => new(
            source,
            this,
            parent,
            _kind(source),
            _kindHierarchy(source),
            _id(source),
            ToReadOnlySet(_classes(source)),
            ToReadOnlySet(_pseudoStates(source)));

    private static IReadOnlySet<string> ToReadOnlySet(IEnumerable<string>? source)
    {
        if (source is null)
        {
            return EmptyStringSet.Instance;
        }

        if (source is IReadOnlySet<string> set)
        {
            return set;
        }

        var hashSet = new HashSet<string>(source, StringComparer.Ordinal);
        return hashSet.Count == 0 ? EmptyStringSet.Instance : hashSet;
    }

    private static readonly ChildAccessor s_flatChildren =
        _ => Array.Empty<global::System.Management.Automation.PSObject>();

    private static readonly ClassSelector s_emptyClasses =
        _ => Array.Empty<string>();

    private static readonly PseudoStateSelector s_emptyPseudoStates =
        _ => Array.Empty<string>();

    /// <summary>
    /// Default <see cref="KindSelector"/>: <c>TypeNames[0]</c> as <see cref="BareTypeName"/> gives
    /// it, else the runtime type's name, else <c>PSObject</c>.
    /// </summary>
    /// <param name="source">The object.</param>
    /// <returns>The kind; never <see langword="null"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is <see langword="null"/>.</exception>
    public static string DefaultKind(global::System.Management.Automation.PSObject source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var first = source.TypeNames.Count > 0 ? source.TypeNames[0] : null;
        if (!string.IsNullOrEmpty(first))
        {
            return BareTypeName(first);
        }

        var type = source.BaseObject?.GetType();
        return type is null ? "PSObject" : BareTypeName(type.Name);
    }

    /// <summary>
    /// Default <see cref="KindHierarchySelector"/>: the object's full <c>TypeNames</c> chain
    /// (most-derived first), each namespace stripped and de-duplicated in order — e.g. a
    /// <c>Get-ChildItem</c> file yields <c>FileInfo</c>, <c>FileSystemInfo</c>,
    /// <c>MarshalByRefObject</c>, <c>Object</c>. This lets a base-type selector
    /// (<c>FileSystemInfo</c>) match every derived kind. Falls back to the runtime type name when
    /// <c>TypeNames</c> is empty.
    /// </summary>
    /// <param name="source">The object.</param>
    /// <returns>The chain, most-derived first; empty when there is no type name at all.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is <see langword="null"/>.</exception>
    public static IReadOnlyList<string> DefaultKindHierarchy(global::System.Management.Automation.PSObject source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var names = source.TypeNames;
        if (names is null || names.Count == 0)
        {
            var fallbackType = source.BaseObject?.GetType();
            var fallback = fallbackType is null ? null : BareTypeName(fallbackType.Name);
            return string.IsNullOrEmpty(fallback) ? Array.Empty<string>() : new[] { fallback };
        }

        var result = new List<string>(names.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            if (string.IsNullOrEmpty(name))
            {
                continue;
            }

            var bare = BareTypeName(name);
            if (seen.Add(bare))
            {
                result.Add(bare);
            }
        }

        return result;
    }

    /// <summary>
    /// A type name as a CSS element name: namespace and generic arity/arguments stripped, so
    /// <c>System.Collections.Generic.List`1[[System.String, System.Private.CoreLib, …]]</c>
    /// becomes <c>List</c> (cutting at the last '.' of the whole string would land inside the
    /// generic argument's assembly name). A nested type keeps only its own name
    /// (<c>Outer+Inner</c> → <c>Inner</c>), and a CIM instance type
    /// (<c>…CimInstance#root/cimv2/Win32_Process</c>) becomes its CIM class (<c>Win32_Process</c>).
    /// </summary>
    /// <param name="typeName">A .NET or PowerShell type name.</param>
    /// <returns>The bare name.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="typeName"/> is <see langword="null"/>.</exception>
    public static string BareTypeName(string typeName)
    {
        ArgumentNullException.ThrowIfNull(typeName);

        // A CIM instance: Microsoft.Management.Infrastructure.CimInstance#root/cimv2/Win32_Process
        // is a Win32_Process (the class after the namespace path), not "CimInstance#root/...".
        var hash = typeName.IndexOf('#', StringComparison.Ordinal);
        if (hash >= 0 && hash < typeName.Length - 1)
        {
            var cimClass = typeName[(hash + 1)..];
            var slash = cimClass.LastIndexOf('/');
            cimClass = slash >= 0 ? cimClass[(slash + 1)..] : cimClass;
            if (cimClass.Length > 0)
            {
                return cimClass;
            }
        }

        var end = typeName.IndexOfAny(['`', '[']);
        var name = end >= 0 ? typeName[..end] : typeName;
        var lastDot = name.LastIndexOf('.');
        name = lastDot >= 0 ? name[(lastDot + 1)..] : name;

        // A nested type: Outer+Inner → Inner.
        var plus = name.LastIndexOf('+');
        return plus >= 0 ? name[(plus + 1)..] : name;
    }

    /// <summary>
    /// Default <see cref="IdSelector"/>: reads <c>Id</c> then <c>Name</c> properties. A property
    /// getter that throws (a ScriptProperty, a disposed object) yields no id rather than failing
    /// the whole wrap. A hashtable key of either name counts, as <c>$obj.Id</c> reads it.
    /// </summary>
    /// <param name="source">The object.</param>
    /// <returns>The first of the two values that is present and not <see langword="null"/>, as a
    /// string, or <see langword="null"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is <see langword="null"/>.</exception>
    public static string? DefaultId(global::System.Management.Automation.PSObject source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return SafeValue(source, "Id")?.ToString() ?? SafeValue(source, "Name")?.ToString();
    }

    private static object? SafeValue(global::System.Management.Automation.PSObject source, string name)
        => TryReadMember(source, name, out var value) ? value : null;

    /// <summary>
    /// Read a member of a wrapped object the way PowerShell's <c>$obj.Name</c> does: a dictionary
    /// key first (a hashtable's keys are not in <c>PSObject.Properties</c>), then a property. A
    /// getter that throws (a ScriptProperty, a disposed object) reads as no member.
    /// </summary>
    internal static bool TryReadMember(global::System.Management.Automation.PSObject source, string name, out object? value)
    {
        try
        {
            if (source.BaseObject is System.Collections.IDictionary dictionary && dictionary.Contains(name))
            {
                value = dictionary[name];
                return true;
            }

            var prop = source.Properties[name];
            if (prop is null)
            {
                value = null;
                return false;
            }

            value = prop.Value;
            return true;
        }
        catch (Exception ex) when (ex is global::System.Management.Automation.GetValueException
            or global::System.Management.Automation.ExtendedTypeSystemException
            or global::System.Management.Automation.RuntimeException
            or InvalidOperationException
            or NotSupportedException
            or ObjectDisposedException)
        {
            value = null;
            return false;
        }
    }

    /// <summary>
    /// Compose a <see cref="ClassSelector"/> from a sequence of <c>(class-name, predicate)</c>
    /// rules. Each rule's predicate is tested; if true, the class name is included.
    /// </summary>
    /// <param name="rules">The rules, tested in order. The array is kept, not copied.</param>
    /// <returns>A selector that runs every rule against each object. A predicate that throws
    /// makes the wrap throw.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="rules"/> is <see langword="null"/>.</exception>
    public static ClassSelector ClassesFromRules(params (string ClassName, Predicate<global::System.Management.Automation.PSObject> Predicate)[] rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var captured = rules;
        return source =>
        {
            var list = new List<string>(captured.Length);
            foreach (var rule in captured)
            {
                if (rule.Predicate(source))
                {
                    list.Add(rule.ClassName);
                }
            }

            return list;
        };
    }

    /// <summary>
    /// Resolve classes from a named property on the PSObject. The property value may be a
    /// string of whitespace-separated class names (like an HTML <c>class</c> attribute), or any
    /// sequence — a PowerShell array (<c>object[]</c>), <c>IEnumerable&lt;string&gt;</c> — whose
    /// elements (unwrapped from <c>PSObject</c>) are each class names (or whitespace-separated
    /// lists of them). A missing property, a <see langword="null"/> value, or a getter that throws
    /// gives no classes.
    /// </summary>
    /// <param name="propertyName">The property (or hashtable key) to read.</param>
    /// <returns>A selector that reads the property of each object.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="propertyName"/> is <see langword="null"/>.</exception>
    public static ClassSelector ClassesFromProperty(string propertyName)
    {
        ArgumentNullException.ThrowIfNull(propertyName);
        return source =>
        {
            var value = SafeValue(source, propertyName);
            if (value is global::System.Management.Automation.PSObject wrapped)
            {
                value = wrapped.BaseObject;
            }

            if (value is null)
            {
                return Array.Empty<string>();
            }

            var classes = new List<string>();
            if (value is string single)
            {
                AddClassNames(classes, single);
            }
            else if (value is System.Collections.IEnumerable sequence)
            {
                foreach (var item in sequence)
                {
                    var element = item is global::System.Management.Automation.PSObject p ? p.BaseObject : item;
                    if (element is not null)
                    {
                        AddClassNames(classes, element.ToString());
                    }
                }
            }
            else
            {
                AddClassNames(classes, value.ToString());
            }

            return classes;
        };
    }

    private static void AddClassNames(List<string> classes, string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        classes.AddRange(text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }
}
