namespace Strata.Layout.Yoga.Tests;

using System.Text;
using System.Text.Json;
using Strata.Core;
using Strata.Css;
using Strata.Properties.Styling;

/// <summary>
/// Upstream Yoga's generated fixture suite (gentest: HTML fixtures whose expected layouts Chrome
/// produced), run through Strata's CSS → cascade → <see cref="YogaLayoutPass"/> path, LTR only.
/// <c>Gentest/yoga-gentest.json</c> is converted by <c>Gentest/gentest2json.py</c> from
/// facebook/yoga@5014f7d <c>javascript/tests/generated/*.test.ts</c> (MIT). Only the cases whose
/// every style maps onto a Strata property are included (244 of 617); the rest need border,
/// per-edge padding/margin, flex-wrap, align-self/-content, order, aspect-ratio or a measure function.
/// </summary>
public sealed class YogaGentestTests
{
    // Gentest lays out every div with Yoga's defaults, which differ from CSS's initial values.
    private const string GentestDefaults = "display: flex; flex-direction: column; flex-shrink: 0; position: relative; ";

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private static readonly Lazy<Dictionary<string, GentestCase>> Cases = new(() =>
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Gentest", "yoga-gentest.json");
        var cases = JsonSerializer.Deserialize<GentestCase[]>(File.ReadAllText(path), JsonOptions)!;
        return cases.ToDictionary(c => $"{c.File}/{c.Name}");
    });

    private const string AutoMinSize =
        "Yoga.Net 3.2.3 predates upstream Yoga's automatic minimum size (CSS min-width/min-height: auto for flex items).";

    private const string Baseline =
        "Yoga.Net 3.2.3 predates upstream Yoga's baseline-alignment fixes (baseline of a row nested in a column, display:none first child).";

    /// <summary>Cases where Strata knowingly differs from Chrome, with the reason.</summary>
    private static readonly Dictionary<string, string> KnownDivergences = new()
    {
        ["YGAutoMinSizeTest/auto_min_size_counts_child_height"] = AutoMinSize,
        ["YGAutoMinSizeTest/auto_min_size_counts_widest_child_of_column"] = AutoMinSize,
        ["YGAutoMinSizeTest/auto_min_size_item_width_larger_than_content"] = AutoMinSize,
        ["YGAutoMinSizeTest/auto_min_size_child_width_larger_than_content"] = AutoMinSize,
        ["YGAutoMinSizeTest/auto_min_size_child_width_smaller_than_content"] = AutoMinSize,
        ["YGAutoMinSizeTest/auto_min_size_child_min_width"] = AutoMinSize,
        ["YGAutoMinSizeTest/auto_min_size_child_max_width"] = AutoMinSize,
        ["YGAutoMinSizeTest/auto_min_size_child_percent_width"] = AutoMinSize,
        ["YGAutoMinSizeTest/auto_min_size_counts_column_gaps"] = AutoMinSize,
        ["YGAutoMinSizeTest/auto_min_size_counts_row_gaps"] = AutoMinSize,
        ["YGAutoMinSizeTest/auto_min_size_gaps_skip_cross_axis_and_absolute_children"] = AutoMinSize,
        ["YGAutoMinSizeTest/auto_min_size_percent_gap_counts_as_zero"] = AutoMinSize,
        ["YGAlignItemsTest/align_baseline_child_display_none_first"] = Baseline,
        ["YGAlignItemsTest/align_baseline_row_of_fixed_size_items_in_column"] = Baseline,
        ["YGAlignItemsTest/align_baseline_row_of_content_sized_items_in_column"] = Baseline,
        ["YGRoundingTest/rounding_fractional_input_3"] =
            "gentest rounds each offset relative to its parent; Strata rounds absolute edges so nested boxes never drift (top 65, not 64).",
    };

    public static TheoryData<string> CaseNames()
    {
        var data = new TheoryData<string>();
        foreach (var name in Cases.Value.Keys.Where(k => !KnownDivergences.ContainsKey(k)).Order(StringComparer.Ordinal))
        {
            data.Add(name);
        }

        return data;
    }

    [Fact]
    public void Suite_is_loaded_and_every_known_divergence_names_a_case()
    {
        Cases.Value.Count.Should().Be(244);
        Cases.Value.Keys.Should().Contain(KnownDivergences.Keys);
    }

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void Matches_chrome_layout(string caseName)
    {
        var c = Cases.Value[caseName];
        var tree = new Dictionary<string, LayoutTestNode>();
        var css = new StringBuilder();
        foreach (var n in c.Nodes)
        {
            tree[n.Id] = new LayoutTestNode("Box", id: n.Id);
            css.Append('#').Append(n.Id).Append(" { ").Append(GentestDefaults);
            foreach (var declaration in n.Css)
            {
                css.Append(declaration).Append("; ");
            }

            css.Append("}\n");
        }

        foreach (var n in c.Nodes.Where(n => n.Parent is not null))
        {
            tree[n.Parent!].Add(tree[n.Id]);
        }

        var registry = StylingProperties.CreateRegistry();
        LayoutProperties.RegisterAll(registry);
        var parsed = new CssStylesheetParser(new CssSelectorLanguage(), registry).Parse(css.ToString());
        parsed.Diagnostics.Should().BeEmpty();
        var sheet = parsed.Stylesheet;

        var root = tree[c.Nodes[0].Id];
        var layout = YogaLayoutPass.Compute(root, new Cascade(registry).Compute(root, sheet), Size.Unbounded);

        var parents = c.Nodes.ToDictionary(n => n.Id, n => n.Parent);
        var mismatches = new List<string>();
        foreach (var (id, expected) in c.Expected)
        {
            var rect = layout.GetRect(tree[id]);
            var origin = parents[id] is { } parent ? layout.GetRect(tree[parent]) : default;
            var actual = new Dictionary<string, int>
            {
                ["left"] = rect.X - origin.X,
                ["top"] = rect.Y - origin.Y,
                ["width"] = rect.Width,
                ["height"] = rect.Height,
            };
            foreach (var (edge, value) in expected)
            {
                if (actual[edge] != value)
                {
                    mismatches.Add($"{id}.{edge}: expected {value}, got {actual[edge]}");
                }
            }
        }

        mismatches.Should().BeEmpty();
    }

    private sealed record GentestNode(string Id, string? Parent, string[] Css);

    private sealed record GentestCase(string File, string Name, GentestNode[] Nodes, Dictionary<string, Dictionary<string, double>> Expected);
}
