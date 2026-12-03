using System.Globalization;
using Strata.Core.Properties;
using Strata.Interaction;
using Strata.Properties.Styling;

namespace Strata.Render.Spectre.Tests;

/// <summary>
/// docs/guide/properties.md lists every registered property with its initial value and whether it
/// inherits. These tests read that page and fail when a descriptor and the page disagree, so the
/// reference cannot drift from the code.
/// </summary>
public class PropertyGuideTests
{
    private static readonly IPropertyRegistry Registry = CreateRegistry();

    private static IPropertyRegistry CreateRegistry()
    {
        var registry = StylingProperties.CreateRegistry();
        LayoutProperties.RegisterAll(registry);
        InteractionProperties.RegisterAll(registry);
        return registry;
    }

    public static TheoryData<string> PropertyNames()
    {
        var data = new TheoryData<string>();
        foreach (var descriptor in Registry.All)
        {
            data.Add(descriptor.Name);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(PropertyNames))]
    public void Every_property_has_a_row_with_its_initial_value_and_inheritance(string name)
    {
        Registry.TryGet(name, out var descriptor).Should().BeTrue();
        var row = RowFor(name);
        row.Should().NotBeNull($"docs/guide/properties.md should have a table row for '{name}'");

        if (descriptor is IShorthandPropertyDescriptor shorthand)
        {
            // The shorthand table: | `padding` | `padding-top`, `-right`, ... | value |
            row![1].Should().Contain(shorthand.Longhands[0], $"the row for '{name}' names its longhands");
            return;
        }

        // Styling and interaction tables: | name | values | initial | inherited | renderer |.
        // Layout table: | name | values | initial | renderer |, under "None of these inherit".
        row![2].Should().Contain(InitialText(descriptor!.Initial), $"the initial value of '{name}'");
        if (row.Length == 5)
        {
            row[3].Trim().Should().Be(descriptor.Inherits ? "yes" : "no", $"whether '{name}' inherits");
        }
        else
        {
            descriptor.Inherits.Should().BeFalse($"'{name}' is in the layout table, whose properties do not inherit");
        }
    }

    [Fact]
    public void Every_documented_property_is_registered()
    {
        foreach (var name in DocumentedNames())
        {
            Registry.TryGet(name, out _).Should().BeTrue($"docs/guide/properties.md documents '{name}'");
        }
    }

    private static string InitialText(IPropertyValue initial) => initial switch
    {
        ColorValue { A: 0 } => "`transparent`",
        EnumValue e => $"`{e.Value}`",
        LengthValue { Unit: LengthUnit.Auto } => "`auto`",
        LengthValue l => $"`{l.Value.ToString(CultureInfo.InvariantCulture)}`",
        NumberValue n => $"`{n.Value.ToString(CultureInfo.InvariantCulture)}`",
        TrackListValue { Tracks.IsDefaultOrEmpty: true } => "none",
        CommandValue { Bindings.IsDefaultOrEmpty: true } => "none",
        _ => throw new InvalidOperationException($"No documented form for initial value {initial}."),
    };

    // The property tables: rows whose first cell starts with a code span. A first cell may list
    // several properties (`width`, `height`).
    private static IEnumerable<(string[] Names, string[] Cells)> Rows()
    {
        foreach (var line in File.ReadAllLines(GuidePath()))
        {
            if (!line.StartsWith("| `", StringComparison.Ordinal))
            {
                continue;
            }

            var cells = line.Trim().Trim('|').Split('|');
            var names = cells[0].Split(',')
                .Select(n => n.Trim().Trim('`'))
                .Where(n => n.Length > 0 && n.All(c => char.IsAsciiLetterLower(c) || c == '-'))
                .ToArray();
            yield return (names, cells);
        }
    }

    private static string[]? RowFor(string name)
        => Rows().Where(r => r.Names.Contains(name)).Select(r => r.Cells).FirstOrDefault();

    // Rows in the property tables only (the keyword and value-syntax tables start with other text).
    private static IEnumerable<string> DocumentedNames()
        => Rows().Where(r => r.Cells.Length >= 3 && !r.Cells[0].Contains("initial", StringComparison.Ordinal))
            .SelectMany(r => r.Names)
            .Where(n => n is not ("initial" or "inherit" or "unset" or "revert"));

    private static string GuidePath()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "docs", "guide", "properties.md");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException("docs/guide/properties.md not found above " + AppContext.BaseDirectory);
    }
}
