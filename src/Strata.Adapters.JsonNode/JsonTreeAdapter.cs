using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;

namespace Strata.Adapters.JsonNode;

/// <summary>
/// Wraps <see cref="System.Text.Json.Nodes.JsonNode"/> instances as <see cref="ITreeNode"/>s.
/// </summary>
/// <remarks>
/// Children of a <see cref="JsonObject"/> are its named properties; children of a
/// <see cref="JsonArray"/> are its elements. <see cref="JsonValue"/> nodes have no children.
///
/// <para>Wrappers are cached per source <see cref="System.Text.Json.Nodes.JsonNode"/> via
/// <see cref="ConditionalWeakTable{TKey,TValue}"/>, satisfying identity semantics without
/// preventing GC of the wrapped node. A node wrapped on its own is the root of its own tree
/// (no parent), separate from the wrapper a walk from the real root gives it.</para>
///
/// <para>A <see langword="null"/> member or element (JSON <c>null</c>) is not a child, and an
/// object's <c>$type</c> and <c>$id</c> properties are metadata (see <see cref="JsonTreeNode"/>),
/// not children.</para>
///
/// <para>Thread safety: the caches are safe to use from several threads, but a
/// <see cref="System.Text.Json.Nodes.JsonNode"/> is not: do not change the JSON while a tree
/// over it is being read.</para>
/// </remarks>
public sealed class JsonTreeAdapter : ITreeAdapter<global::System.Text.Json.Nodes.JsonNode>
{
    // Roots and children are cached apart: wrapping a member on its own makes it the root of its
    // own tree, and must not hand that parentless wrapper to a later walk from the real root.
    private readonly ConditionalWeakTable<global::System.Text.Json.Nodes.JsonNode, JsonTreeNode> _roots = new();
    private readonly ConditionalWeakTable<global::System.Text.Json.Nodes.JsonNode, JsonTreeNode> _children = new();

    /// <inheritdoc/>
    public ITreeNode Wrap(global::System.Text.Json.Nodes.JsonNode source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!_roots.TryGetValue(source, out var root))
        {
            root = new JsonTreeNode(source, this, parent: null, name: null);
            _roots.AddOrUpdate(source, root);
        }

        return root;
    }

    internal JsonTreeNode WrapChild(global::System.Text.Json.Nodes.JsonNode source, JsonTreeNode parent, string? name)
    {
        // A JsonNode has one parent at a time, so one wrapper per node — unless it was moved
        // (removed and added elsewhere) since it was wrapped: then it is a new position.
        if (_children.TryGetValue(source, out var existing)
            && ReferenceEquals(existing.Parent, parent)
            && string.Equals(existing.NameInParent, name, StringComparison.Ordinal))
        {
            return existing;
        }

        var node = new JsonTreeNode(source, this, parent, name);
        _children.AddOrUpdate(source, node);
        return node;
    }

    internal IEnumerable<ITreeNode> EnumerateChildren(JsonTreeNode node)
    {
        switch (node.Source)
        {
            case JsonObject obj:
                foreach (var (k, v) in obj)
                {
                    if (v is null)
                    {
                        continue;
                    }

                    // Skip $type / $id reserved properties — they're metadata, not children.
                    if (k is "$type" or "$id")
                    {
                        continue;
                    }

                    yield return WrapChild(v, node, k);
                }

                break;

            case JsonArray arr:
                foreach (var v in arr)
                {
                    if (v is null)
                    {
                        continue;
                    }

                    yield return WrapChild(v, node, name: null);
                }

                break;
        }
    }
}
