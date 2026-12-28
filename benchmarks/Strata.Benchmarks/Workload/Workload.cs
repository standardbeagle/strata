using System.Globalization;
using System.Text;
using Strata.Core;
using Strata.Css;
using Strata.Properties.Styling;

namespace Strata.Benchmarks;

/// <summary>
/// Seeded, reproducible workloads: a process-explorer-shaped tree (an app header, panels each
/// holding a header, a table of rows of cells with labels, and a footer) and a 100-rule
/// stylesheet that mixes type, class, id, attribute, pseudo-state, structural, descendant, child,
/// sibling, <c>:not()</c>/<c>:is()</c> and <c>:has()</c> selectors. The same seed always gives the
/// same tree and sheet.
/// </summary>
public static class Workload
{
    public const int Seed = 20261203;

    public static readonly string[] Columns = ["name", "pid", "user", "cpu", "mem", "status"];
    private static readonly string[] Statuses = ["running", "sleeping", "stopped", "zombie"];
    private static readonly string[] Users = ["root", "andy", "svc-web", "svc-db", "nobody"];
    private static readonly string[] Names = ["chrome", "pwsh", "dotnet", "sshd", "nginx", "postgres", "vim", "node", "systemd", "kworker"];

    /// <summary>The registry the sheets are parsed against: styling and layout properties.</summary>
    public static IPropertyRegistry Registry()
    {
        var registry = StylingProperties.CreateRegistry();
        LayoutProperties.RegisterAll(registry);
        return registry;
    }

    /// <summary>A tree of about <paramref name="nodes"/> nodes (the exact count is
    /// <c>root.DescendantsAndSelf().Count()</c>), its rows spread over <paramref name="panels"/>
    /// tables (default: one per 500 nodes).</summary>
    public static BenchNode Tree(int nodes, int? panels = null, int seed = Seed)
    {
        var rng = new Random(seed);
        var root = new BenchNode("App", "main");
        var top = root.Add(new BenchNode("Header")).WithClass("top");
        top.Add(new BenchNode("Title")).WithAttribute("text", "Process explorer");
        top.Add(new BenchNode("Button")).WithClass("primary").WithAttribute("text", "Refresh");
        top.Add(new BenchNode("Button")).WithClass("danger").WithAttribute("text", "Kill");

        // Per panel: panel, header, title, button, table, footer, status = 7, plus 13 per row
        // (the row, 6 cells, 6 labels).
        var panelCount = panels ?? Math.Max(1, nodes / 500);
        var rowsPerPanel = Math.Max(1, ((nodes - 4) / panelCount - 7) / 13);
        for (var p = 0; p < panelCount; p++)
        {
            var panel = root.Add(new BenchNode("Panel", p == 0 ? "procs" : null));
            var header = panel.Add(new BenchNode("Header"));
            header.Add(new BenchNode("Title")).WithAttribute("text", "Panel " + p.ToString(CultureInfo.InvariantCulture));
            header.Add(new BenchNode("Button")).WithClass("collapse").WithAttribute("text", "-");
            var table = panel.Add(new BenchNode("Table")).WithClass("procs");
            for (var r = 0; r < rowsPerPanel; r++)
            {
                table.Add(Row(rng, r));
            }

            var footer = panel.Add(new BenchNode("Footer"));
            footer.Add(new BenchNode("Status")).WithAttribute("text", rowsPerPanel.ToString(CultureInfo.InvariantCulture) + " processes");
        }

        return root;
    }

    private static BenchNode Row(Random rng, int index)
    {
        var status = Statuses[rng.Next(Statuses.Length)];
        var user = Users[rng.Next(Users.Length)];
        var name = Names[rng.Next(Names.Length)];
        var row = new BenchNode("Row")
            .WithClass(index % 2 == 0 ? "even" : "odd")
            .WithAttribute("status", status)
            .WithAttribute("user", user)
            .WithAttribute("name", name);
        var roll = rng.Next(100);
        if (roll < 10)
        {
            row.WithClass("warn");
        }
        else if (roll < 12)
        {
            row.WithClass("pinned");
        }

        if (rng.Next(50) == 0)
        {
            row.WithPseudoState("selected");
        }

        foreach (var col in Columns)
        {
            var cell = row.Add(new BenchNode("Cell")).WithAttribute("col", col);
            var label = cell.Add(new BenchNode("Label"));
            switch (col)
            {
                case "name":
                    label.WithAttribute("text", name);
                    break;
                case "user":
                    label.WithAttribute("text", user);
                    break;
                case "status":
                    label.WithAttribute("text", status);
                    if (status == "zombie")
                    {
                        label.WithClass("error");
                    }

                    break;
                default:
                    cell.WithClass("num");
                    label.WithAttribute("text", rng.Next(0, 10000).ToString(CultureInfo.InvariantCulture));
                    break;
            }
        }

        return row;
    }

    /// <summary>Every row of <paramref name="root"/>'s tree, in document order.</summary>
    public static IReadOnlyList<BenchNode> Rows(BenchNode root)
        => root.DescendantsAndSelf().Where(n => n.Kind == "Row").ToList();

    /// <summary>A row in the middle of the tree: the one the update benchmarks change.</summary>
    public static BenchNode MiddleRow(BenchNode root)
    {
        var rows = Rows(root);
        return rows[rows.Count / 2];
    }

    /// <summary>The CSS source of a <paramref name="rules"/>-rule sheet. With
    /// <paramref name="withHas"/> false, the <c>:has()</c> rules are replaced by rules of the
    /// same shape without it.</summary>
    public static string SheetSource(int rules = 100, bool withHas = true, int seed = Seed)
    {
        var rng = new Random(seed);
        var css = new StringBuilder();
        for (var i = 0; i < rules; i++)
        {
            var selector = Selectors[i % Selectors.Length](rng, withHas);
            css.Append(selector).Append(" { ").Append(Declarations(rng)).Append(" }\n");
        }

        return css.ToString();
    }

    public static IStylesheet Sheet(IPropertyRegistry registry, int rules = 100, bool withHas = true, int seed = Seed)
        => new CssStylesheetParser(new CssSelectorLanguage(), registry).Parse(SheetSource(rules, withHas, seed)).ThrowIfErrors();

    private static string Pick(Random rng, params string[] options) => options[rng.Next(options.Length)];

    // 32 selector shapes, cycled: a 100-rule sheet holds each 3 or 4 times with different keys.
    private static readonly Func<Random, bool, string>[] Selectors =
    [
        (r, _) => "Row",
        (r, _) => "Row." + Pick(r, "odd", "even", "warn", "pinned"),
        (r, _) => $"Row[status=\"{Pick(r, Statuses)}\"]",
        (r, _) => $"Row[user^=\"{Pick(r, "svc", "ro", "an")}\"]",
        (r, _) => "Cell.num",
        (r, _) => $"Cell[col=\"{Pick(r, Columns)}\"]",
        (r, _) => "Row:" + Pick(r, "hovered", "selected", "focused"),
        (r, _) => Pick(r, "Row:hovered Cell", "Row:selected > Cell.num", "Row:focused Label"),
        (r, _) => $"Table Row.{Pick(r, "warn", "odd", "pinned")} Label",
        (r, _) => $"Panel .{Pick(r, "warn", "num", "error")} Label",
        (r, _) => "Row:focused + Row",
        (r, _) => Pick(r, "Header ~ Table", "Table ~ Footer Status"),
        (r, _) => "Row.pinned ~ Row." + Pick(r, "warn", "odd"),
        (r, _) => Pick(r, "Cell:first-child", "Cell:last-child", "Row:nth-child(2n+1)", "Row:nth-of-type(5n)"),
        (r, has) => has ? "Row:has(Label.error)" : "Row[status=\"zombie\"]",
        (r, has) => has ? "Panel:has(Row.pinned) > Header Title" : "Panel > Header Title",
        (r, _) => "Cell:not(.num)",
        (r, _) => $":is(Button, Title).{Pick(r, "primary", "danger", "collapse")}",
        (r, _) => Pick(r, "Button:hovered", "Button.primary:focused", "Button[disabled]"),
        (r, _) => Pick(r, "#main > Header Title", "#procs Row.warn"),
        (r, _) => $"Label[text*=\"{Pick(r, "sh", "svc", "00", "node")}\"]",
        (r, _) => "Footer Status",
        (r, _) => "Table > Row:last-child Cell",
        (r, _) => "Row.warn:not(:selected) Cell[col=\"cpu\"]",
        (r, _) => "Panel:first-of-type Table Row:nth-child(-n+3)",
        (r, _) => "Header > Button" + Pick(r, ":hovered", ":focused", ".danger"),
        (r, _) => $"Row[name=\"{Pick(r, Names)}\"] Label",
        (r, _) => "Cell.num > Label",
        (r, _) => "Table Cell:" + Pick(r, "hovered", "focused"),
        (r, _) => "App > Panel:" + Pick(r, "focused", "expanded"),
        (r, _) => "Row.odd + Row.warn",
        (r, _) => $"Row:where(.{Pick(r, "odd", "even")}) Cell[col=\"{Pick(r, "name", "user")}\"]",
    ];

    private static string Declarations(Random rng)
    {
        var count = 1 + rng.Next(3);
        var parts = new List<string>(count);
        var used = new HashSet<int>();
        while (parts.Count < count)
        {
            var which = rng.Next(7);
            if (!used.Add(which))
            {
                continue;
            }

            parts.Add(which switch
            {
                0 => "color: " + Pick(rng, "red", "green", "yellow", "brightblue", "gray", "#88ccff", "rgb(200, 120, 40)"),
                1 => "background: " + Pick(rng, "black", "#202020", "blue", "transparent"),
                2 => "font-weight: " + Pick(rng, "bold", "normal"),
                3 => "font-style: " + Pick(rng, "italic", "normal"),
                4 => "text-decoration: " + Pick(rng, "underline", "none"),
                5 => "text-align: " + Pick(rng, "left", "right", "center"),
                _ => "padding: " + Pick(rng, "0", "0 1", "1 2"),
            } + ";");
        }

        return string.Join(" ", parts);
    }

    /// <summary>The CSS of the layout benchmark: the table laid out with flexbox, numeric columns
    /// right-aligned, the name column taking the free width.</summary>
    public const string TableLayoutCss = """
        App { display: flex; flex-direction: column; }
        Panel { display: flex; flex-direction: column; border: rounded gray; }
        Header { display: flex; flex-direction: row; gap: 1; }
        Title { flex-grow: 1; font-weight: bold; }
        Table { display: flex; flex-direction: column; }
        Row { display: flex; flex-direction: row; gap: 1; }
        Row.odd { background: #202020; }
        Row:hovered { background: blue; }
        Cell { width: 10; }
        Cell[col="name"] { flex-grow: 1; min-width: 12; }
        Cell.num { text-align: right; }
        Row[status="zombie"] Label { color: gray; font-style: italic; }
        Footer { display: flex; flex-direction: row; }
        """;
}
