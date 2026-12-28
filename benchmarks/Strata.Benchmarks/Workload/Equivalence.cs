namespace Strata.Benchmarks;

/// <summary>Checks that two cascade results agree on every node: the matched rules in
/// precedence order and where each styling property's value comes from.</summary>
public static class Equivalence
{
    private static readonly string[] Properties =
        ["color", "background", "font-weight", "font-style", "text-decoration", "text-align", "padding-left"];

    /// <summary>The first difference between <paramref name="expected"/> and
    /// <paramref name="actual"/>, or <see langword="null"/> when they agree.</summary>
    public static string? FirstDifference(ICascadeResult expected, ICascadeResult actual, BenchNode root)
    {
        foreach (var node in root.DescendantsAndSelf())
        {
            var want = expected.GetMatchedRules(node);
            var got = actual.GetMatchedRules(node);
            if (want.Count != got.Count)
            {
                return $"{node.Kind}: {got.Count} matched rules, expected {want.Count}";
            }

            for (var i = 0; i < want.Count; i++)
            {
                if (!ReferenceEquals(want[i].Rule, got[i].Rule))
                {
                    return $"{node.Kind}: matched rule {i} differs";
                }
            }

            foreach (var property in Properties)
            {
                var a = expected.GetOrigin(node, property);
                var b = actual.GetOrigin(node, property);
                if (a.Kind != b.Kind || !ReferenceEquals(a.Rule, b.Rule) || !ReferenceEquals(a.InheritedFrom, b.InheritedFrom))
                {
                    return $"{node.Kind}: origin of {property} differs";
                }
            }
        }

        return null;
    }

    public static void Assert(ICascadeResult expected, ICascadeResult actual, BenchNode root, string what)
    {
        if (FirstDifference(expected, actual, root) is { } difference)
        {
            throw new InvalidOperationException($"{what}: incremental update differs from a fresh cascade ({difference}).");
        }
    }
}
