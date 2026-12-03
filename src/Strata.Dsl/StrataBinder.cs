using System.Text.Json.Nodes;

namespace Strata.Dsl;

/// <summary>
/// Resolves data bindings on a UI tree against the reactive store's state. An element with a
/// <c>bind-text</c> attribute gets its <c>text</c> attribute set from the JSONPath-resolved
/// scalar; an element with <c>bind-data</c> gets its <c>data</c> attribute set from the resolved
/// array. The binder mutates element attributes in place, then the host re-cascades and projects.
/// </summary>
public static class StrataBinder
{
    /// <summary>Apply every binding in the tree rooted at <paramref name="root"/> against <paramref name="state"/>.</summary>
    /// <remarks>A binding path is JSONPath with the limits of <c>JsonPathSelectorLanguage.Parse</c>
    /// (nesting, descendant segments, operators, fan-out); a state deeper than 256 levels binds
    /// nothing.</remarks>
    /// <exception cref="FormatException">A binding path is not valid JSONPath or exceeds a limit.</exception>
    public static void Apply(StrataElement root, JsonObject state)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(state);

        // Iterative, so an element tree of any depth cannot overflow the stack.
        var pending = new Stack<StrataElement>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var element = pending.Pop();
            ApplyNode(element, state);
            var children = element.Children.OfType<StrataElement>().ToList();
            for (var i = children.Count - 1; i >= 0; i--)
            {
                pending.Push(children[i]);
            }
        }
    }

    private static void ApplyNode(StrataElement element, JsonObject state)
    {
        if (element.TryGetAttribute("bind-text", out var textPath) && textPath is string tp)
        {
            var node = ResolveFirst(tp, state);
            if (node is not null)
            {
                element.SetAttribute("text", ScalarString(node));
            }
        }

        if (element.TryGetAttribute("bind-data", out var dataPath) && dataPath is string dp)
        {
            var node = ResolveFirst(dp, state);
            if (node is JsonArray array)
            {
                element.SetAttribute("data", ToDoubleArray(array));
            }
        }

        if (element.TryGetAttribute("bind-class", out var classPath) && classPath is string cp)
        {
            var node = ResolveFirst(cp, state);
            var tokens = node is null
                ? Array.Empty<string>()
                : ScalarString(node).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            element.SetBoundClasses(tokens);
        }
    }

    private static JsonNode? ResolveFirst(string jsonPath, JsonObject state)
    {
        // Invalid paths throw here (fail fast); the host surfaces it to the author.
        var result = Strata.JsonPath.JsonPathGuard.Evaluate(Strata.JsonPath.JsonPathGuard.Parse(jsonPath), state);
        if (result is null)
        {
            return null;
        }

        foreach (var match in result.Matches)
        {
            return match.Value;
        }

        return null;
    }

    private static string ScalarString(JsonNode node)
    {
        if (node is JsonValue value)
        {
            return value.ToString();
        }

        try
        {
            return node.ToJsonString();
        }
        catch (System.Text.Json.JsonException)
        {
            return string.Empty; // nested past the serializer's depth limit
        }
    }

    private static double[] ToDoubleArray(JsonArray array)
    {
        var list = new List<double>(array.Count);
        foreach (var item in array)
        {
            if (item is JsonValue value && value.TryGetValue<double>(out var d))
            {
                list.Add(d);
            }
            else if (item is not null && double.TryParse(item.ToString(), out var parsed))
            {
                list.Add(parsed);
            }
        }

        return list.ToArray();
    }
}
