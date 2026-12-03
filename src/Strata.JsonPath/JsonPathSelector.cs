using System.Text.Json.Nodes;
using Json.Path;

namespace Strata.JsonPath;

/// <summary>
/// An <see cref="ISelector"/> compiled from a single JSONPath (RFC 9535) source string.
/// </summary>
/// <remarks>
/// <para>
/// JSONPath is evaluated against the <see cref="System.Text.Json.Nodes.JsonNode"/> exposed by
/// <see cref="ITreeNode.Underlying"/>. The selector therefore matches any tree whose nodes wrap
/// <c>JsonNode</c> values (for example the <c>JsonTreeAdapter</c>), without this package taking a
/// dependency on any specific adapter: the bridge is the <see cref="ITreeNode.Underlying"/>
/// contract member alone.
/// </para>
/// <para>
/// Result <c>JsonNode</c>s produced by the underlying engine are mapped back to
/// <see cref="ITreeNode"/> instances by reference identity against the tree rooted at the
/// evaluation root, so the returned matches are the same logical nodes the rest of Strata sees.
/// </para>
/// <para>
/// Specificity counts name and index selectors as A, filter selectors (<c>[?…]</c>) as B, and
/// wildcards and slices as C. A match's <see cref="MatchContext.Captures"/> hold the matched
/// node's normalized path under <c>location</c> and each name or index segment of it under
/// <c>$0</c>, <c>$1</c>, ….
/// </para>
/// <para>
/// The selector does not implement <see cref="ISummarizedSelector"/>, so the cascade tests it
/// against every node and re-cascades the whole tree on any change. It is immutable and may be
/// used from several threads at once.
/// </para>
/// <para>
/// Evaluation never throws because of the document: a document deeper than 256 levels, or one the
/// path cannot be evaluated against, matches nothing.
/// </para>
/// </remarks>
public sealed class JsonPathSelector : ISelector
{
    private readonly Json.Path.JsonPath _path;
    private readonly string _source;

    internal JsonPathSelector(string source, Json.Path.JsonPath path, Specificity specificity)
    {
        _source = source;
        _path = path;
        Specificity = specificity;
    }

    /// <inheritdoc/>
    public Specificity Specificity { get; }

    /// <summary>The JSONPath text this selector was parsed from, as given.</summary>
    public string Source => _source;

    /// <inheritdoc/>
    /// <remarks>The path is evaluated from the root of <paramref name="node"/>'s tree (JSONPath
    /// always starts at <c>$</c>), once per root while a <see cref="TreeQueryScope"/> is open and
    /// on every call otherwise. A node whose <see cref="ITreeNode.Underlying"/> is not a
    /// <see cref="JsonNode"/>, or whose root's is not, never matches.</remarks>
    /// <exception cref="ArgumentNullException"><paramref name="node"/> is <see langword="null"/>.</exception>
    public bool Matches(ITreeNode node, out MatchContext context)
    {
        ArgumentNullException.ThrowIfNull(node);
        context = MatchContext.Empty;

        if (node.Underlying is not JsonNode target)
        {
            return false;
        }

        var root = EvaluationRoot(node);
        if (root.Underlying is not JsonNode rootJson)
        {
            return false;
        }

        // Inside a cascade every node of the tree asks: evaluate the path once per root and
        // answer each node from the result, instead of once per node (quadratic).
        var scope = TreeQueryScope.Current;
        if (scope is not null)
        {
            var byValue = scope.GetOrAdd(this, root, () => IndexResults(JsonPathGuard.Evaluate(_path, rootJson)));
            if (byValue.TryGetValue(target, out var hit))
            {
                context = BuildContext(hit);
                return true;
            }

            return false;
        }

        var result = JsonPathGuard.Evaluate(_path, rootJson);
        if (result is null)
        {
            return false;
        }

        foreach (var resultNode in result.Matches)
        {
            if (ReferenceEquals(resultNode.Value, target))
            {
                context = BuildContext(resultNode);
                return true;
            }
        }

        return false;
    }

    /// <summary>The first result node for each matched value, by reference.</summary>
    private static Dictionary<JsonNode, Node> IndexResults(PathResult? result)
    {
        var byValue = new Dictionary<JsonNode, Node>(ReferenceEqualityComparer.Instance);
        if (result is null)
        {
            return byValue;
        }

        foreach (var resultNode in result.Matches)
        {
            if (resultNode.Value is JsonNode value)
            {
                byValue.TryAdd(value, resultNode);
            }
        }

        return byValue;
    }

    /// <inheritdoc/>
    /// <remarks>Matches come in the order the JSONPath engine returns them; a result value that no
    /// node of the tree wraps is skipped. A root whose <see cref="ITreeNode.Underlying"/> is not a
    /// <see cref="JsonNode"/> yields nothing.</remarks>
    /// <exception cref="ArgumentNullException"><paramref name="root"/> is <see langword="null"/>
    /// (thrown when the result is first enumerated).</exception>
    public IEnumerable<Match> Find(ITreeNode root)
    {
        ArgumentNullException.ThrowIfNull(root);

        if (root.Underlying is not JsonNode rootJson)
        {
            yield break;
        }

        var result = JsonPathGuard.Evaluate(_path, rootJson);
        if (result is null)
        {
            yield break;
        }

        Dictionary<JsonNode, ITreeNode>? byUnderlying = null;
        foreach (var resultNode in result.Matches)
        {
            if (resultNode.Value is not JsonNode value)
            {
                continue;
            }

            // One walk of the tree maps every JsonNode to its ITreeNode (iterative, so depth
            // is unbounded), instead of a recursive walk per result.
            byUnderlying ??= IndexTree(root);
            if (byUnderlying.TryGetValue(value, out var matched))
            {
                yield return new Match(matched, BuildContext(resultNode));
            }
        }
    }

    /// <summary>
    /// Captures expose the matched node's normalized JSONPath location (the RFC 9535 normalized
    /// path) under <c>"location"</c>, and each addressable name/index segment as its own capture
    /// keyed by ordinal (<c>"$0"</c>, <c>"$1"</c>, ...) so router projections can read out the
    /// slice that produced a match.
    /// </summary>
    private static MatchContext BuildContext(Node resultNode)
    {
        var location = resultNode.Location?.ToString();
        if (location is null)
        {
            return MatchContext.Empty;
        }

        var captures = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["location"] = location,
        };

        var segments = JsonPathCaptures.AddressableSegments(resultNode.Location);
        for (var i = 0; i < segments.Count; i++)
        {
            captures[$"${i}"] = segments[i];
        }

        return new MatchContext { Captures = captures };
    }

    /// <summary>
    /// Walk to the root of the tree that owns <paramref name="node"/>. JSONPath is always rooted
    /// at <c>$</c>, so a relative <see cref="Matches(ITreeNode, out MatchContext)"/> query is
    /// evaluated against the whole document and then filtered to the candidate node.
    /// </summary>
    private static ITreeNode EvaluationRoot(ITreeNode node)
    {
        var cursor = node;
        while (cursor.Parent is not null)
        {
            cursor = cursor.Parent;
        }

        return cursor;
    }

    private static Dictionary<JsonNode, ITreeNode> IndexTree(ITreeNode root)
    {
        var byUnderlying = new Dictionary<JsonNode, ITreeNode>(ReferenceEqualityComparer.Instance);
        var pending = new Stack<ITreeNode>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (node.Underlying is JsonNode json)
            {
                // Pre-order, first wins: the same node the old depth-first search returned.
                byUnderlying.TryAdd(json, node);
            }

            var children = node.Children.ToList();
            for (var i = children.Count - 1; i >= 0; i--)
            {
                pending.Push(children[i]);
            }
        }

        return byUnderlying;
    }
}
