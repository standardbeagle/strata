using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Strata.Adapters.JsonNode;
using Xunit.Abstractions;

namespace Strata.JsonPath.Tests;

/// <summary>
/// Runs the RFC 9535 JSONPath Compliance Test Suite (ComplianceSuite/cts.json, BSD-2, see
/// ComplianceSuite/README.md) through <see cref="JsonPathSelectorLanguage"/>: an invalid selector
/// must throw <see cref="FormatException"/> from <c>Parse</c>; for a valid one, <c>Find</c> over a
/// <see cref="JsonTreeAdapter"/> tree must return the expected values in order, and <c>Matches</c>
/// (with and without a <see cref="TreeQueryScope"/>) must pick exactly the nodes <c>Find</c> found.
/// </summary>
public class RfcComplianceSuiteTests
{
    private const string NullValues =
        "The expected nodelist holds a JSON null. JsonNode represents null as a C# null, which "
        + "JsonTreeAdapter cannot wrap as a tree node, so Strata cannot return it.";

    private const string NotComparable =
        "JsonPath.Net accepts the invalid selector: RFC 9535 §2.3.5.1 allows only literals, "
        + "singular queries and ValueType functions as comparables, not a parenthesized expression.";

    private const string DoubleNegation =
        "JsonPath.Net accepts the invalid selector: in RFC 9535 §2.3.5.1 a logical-not applies to a "
        + "paren-expr, test-expr or comparison, so `!!@.a` is not in the grammar.";

    private const string MatchAlternation =
        "JsonPath.Net does not anchor the whole I-Regexp for match(): it wraps the pattern as "
        + "^pattern$ without a group, so `ab|cd` becomes `^ab|cd$` (RFC 9535 §2.4.6; RFC 9485 §5).";

    private const string MatchTrailingNewline =
        "JsonPath.Net anchors match() with .NET `$`, which also matches before a final \\n, so "
        + "'ab\\n' matches `ab` (RFC 9535 §2.4.6: the whole string must match).";

    /// <summary>
    /// Suite cases Strata fails, by name, with the reason. A listed case that passes fails
    /// <see cref="Every_case_passes_or_is_a_listed_divergence"/>: remove it from the list.
    /// </summary>
    private static readonly Dictionary<string, string> KnownDivergences = new(StringComparer.Ordinal)
    {
        ["filter, existence, without segments"] = NullValues,
        ["filter, absolute existence, without segments"] = NullValues,
        ["filter, equals self"] = NullValues,
        ["filter, absolute, equals self"] = NullValues,
        ["filter, followed by child segment that selects multiple elements"] = NullValues,
        ["index selector, null element"] = NullValues,
        ["filter, parenthesized expression is not comparable, right"] = NotComparable,
        ["filter, not not exists"] = DoubleNegation,
        ["functions, match, not matched before a trailing newline"] = MatchTrailingNewline,
        ["functions, match, alternation"] = MatchAlternation,
        ["functions, match, alternation, anchored at the start"] = MatchAlternation,
        ["functions, match, alternation, anchored at the end"] = MatchAlternation,
    };

    private static readonly JsonPathSelectorLanguage Lang = new();

    private readonly ITestOutputHelper _output;

    public RfcComplianceSuiteTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void Every_case_passes_or_is_a_listed_divergence()
    {
        var unexpected = new List<string>();
        var stale = new List<string>();
        var byCategory = new SortedDictionary<string, (int Total, int Passed, int LibraryPassed)>(StringComparer.Ordinal);

        foreach (var test in LoadSuite())
        {
            var name = test["name"]!.GetValue<string>();
            var category = name.Split(',')[0].Trim();
            var failure = Run(test);

            var (total, passed, libraryPassed) = byCategory.GetValueOrDefault(category);
            byCategory[category] = (total + 1, passed + (failure is null ? 1 : 0), libraryPassed + (LibraryAlonePasses(test) ? 1 : 0));

            var listed = KnownDivergences.ContainsKey(name);
            if (failure is not null && !listed)
            {
                unexpected.Add($"{name} | {test["selector"]!.GetValue<string>()} | {failure}");
            }
            else if (failure is null && listed)
            {
                stale.Add(name);
            }
        }

        // For the log: Strata's pass count, and JsonPath.Net's on its own (which divergences are the library's).
        foreach (var (category, (total, passed, libraryPassed)) in byCategory)
        {
            _output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{category}: Strata {passed}/{total}, JsonPath.Net alone {libraryPassed}/{total}"));
        }

        _output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"TOTAL: Strata {byCategory.Values.Sum(v => v.Passed)}/{byCategory.Values.Sum(v => v.Total)}, JsonPath.Net alone {byCategory.Values.Sum(v => v.LibraryPassed)}"));

        var report = new StringBuilder();
        if (unexpected.Count > 0)
        {
            report.AppendLine("Cases that fail and are not listed in KnownDivergences:");
            unexpected.ForEach(u => report.AppendLine("  " + u));
        }

        if (stale.Count > 0)
        {
            report.AppendLine("Listed divergences that now pass (remove them from KnownDivergences):");
            stale.ForEach(s => report.AppendLine("  " + s));
        }

        report.ToString().Should().BeEmpty();
    }

    [Fact]
    public void Every_listed_divergence_names_a_suite_case()
    {
        var names = LoadSuite().Select(t => t["name"]!.GetValue<string>()).ToHashSet(StringComparer.Ordinal);
        KnownDivergences.Keys.Where(k => !names.Contains(k)).Should().BeEmpty();
    }

    /// <summary>Runs one case; null when it passes, otherwise why it failed.</summary>
    private static string? Run(JsonNode test)
    {
        var selector = test["selector"]!.GetValue<string>();
        var invalid = test["invalid_selector"]?.GetValue<bool>() == true;

        ISelector parsed;
        try
        {
            parsed = Lang.Parse(selector);
        }
        catch (FormatException)
        {
            return invalid ? null : "rejected a valid selector";
        }

        if (invalid)
        {
            return "accepted an invalid selector";
        }

        if (test["document"]?.DeepClone() is not { } document)
        {
            return "the document is JSON null, which the adapter cannot wrap";
        }

        var tree = new JsonTreeAdapter().Wrap(document);
        var found = parsed.Find(tree).Select(m => m.Node).ToList();
        var got = new JsonArray(found.Select(n => ((JsonNode)n.Underlying!).DeepClone()).ToArray());

        var expected = test["result"] is JsonArray single ? [single] : test["results"]!.AsArray().Select(a => (JsonArray)a!).ToList();
        if (!expected.Any(e => JsonNode.DeepEquals(e, got)))
        {
            return "Find returned " + got.ToJsonString();
        }

        var foundSet = found.ToHashSet();
        var all = AllNodes(tree);
        if (!all.Where(n => parsed.Matches(n, out _)).ToHashSet().SetEquals(foundSet))
        {
            return "Matches disagrees with Find";
        }

        using (TreeQueryScope.Begin())
        {
            if (!all.Where(n => parsed.Matches(n, out _)).ToHashSet().SetEquals(foundSet))
            {
                return "Matches in a TreeQueryScope disagrees with Find";
            }
        }

        return null;
    }

    /// <summary>The same case through JsonPath.Net directly, with no Strata tree in between.</summary>
    private static bool LibraryAlonePasses(JsonNode test)
    {
        var invalid = test["invalid_selector"]?.GetValue<bool>() == true;
        Json.Path.JsonPath path;
        try
        {
            path = Json.Path.JsonPath.Parse(test["selector"]!.GetValue<string>());
        }
        catch (Json.Path.PathParseException)
        {
            return invalid;
        }

        if (invalid)
        {
            return false;
        }

        var got = new JsonArray(path.Evaluate(test["document"]?.DeepClone()).Matches.Select(m => m.Value?.DeepClone()).ToArray());
        var expected = test["result"] is JsonArray single ? [single] : test["results"]!.AsArray().Select(a => (JsonArray)a!).ToList();
        return expected.Any(e => JsonNode.DeepEquals(e, got));
    }

    private static List<ITreeNode> AllNodes(ITreeNode root)
    {
        var all = new List<ITreeNode>();
        var pending = new Stack<ITreeNode>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            all.Add(node);
            foreach (var child in node.Children)
            {
                pending.Push(child);
            }
        }

        return all;
    }

    private static IEnumerable<JsonNode> LoadSuite()
    {
        using var stream = typeof(RfcComplianceSuiteTests).Assembly.GetManifestResourceStream("ComplianceSuite.cts.json")
            ?? throw new InvalidOperationException("ComplianceSuite/cts.json is not embedded.");
        return JsonNode.Parse(stream)!["tests"]!.AsArray().Select(t => t!).ToList();
    }
}
