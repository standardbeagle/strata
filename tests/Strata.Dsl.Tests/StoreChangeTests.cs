using System.Collections;
using System.Text.Json.Nodes;
using FluentAssertions;
using Spectre.Console;
using Strata.Dsl;
using Xunit;

namespace Strata.Dsl.Tests;

/// <summary>
/// The store raises <see cref="StrataStore.Changed"/> only when the state changed, once per batch,
/// and stores the values a PowerShell script hands it (dates, arrays, hashtables) as JSON.
/// </summary>
public sealed class StoreChangeTests
{
    private static (StrataStore Store, Func<int> Changes) Counting(string json = "{}")
    {
        var store = StrataStore.FromJson(json);
        var count = 0;
        store.Changed += (_, _) => count++;
        return (store, () => count);
    }

    [Fact]
    public void Setting_the_value_already_there_raises_nothing()
    {
        var (store, changes) = Counting("""{ "latency": 12 }""");

        store.Set("$.latency", 12);
        store.Set("$.latency", 12.0);
        store.Set("$.latency", 13);

        changes().Should().Be(1);
    }

    [Fact]
    public void Setting_a_new_key_to_null_is_a_change()
    {
        var (store, changes) = Counting();

        store.Set("$.missing", null);

        changes().Should().Be(1);
        store.State.ContainsKey("missing").Should().BeTrue();
    }

    [Fact]
    public void A_batch_raises_one_change_when_it_ends()
    {
        var (store, changes) = Counting();

        using (store.Batch())
        {
            store.Append("$.history", 1, cap: 40);
            store.Set("$.latency", 1);
            using (store.Batch())
            {
                store.Set("$.status", "up");
            }

            changes().Should().Be(0, "nothing is raised until the outermost batch ends");
        }

        changes().Should().Be(1);
    }

    [Fact]
    public void A_batch_that_changed_nothing_raises_nothing()
    {
        var (store, changes) = Counting("""{ "v": 1 }""");

        using (store.Batch())
        {
            store.Set("$.v", 1);
        }

        changes().Should().Be(0);
    }

    [Fact]
    public void Disposing_a_batch_twice_does_not_end_the_enclosing_one()
    {
        var (store, changes) = Counting();

        using (store.Batch())
        {
            var inner = store.Batch();
            store.Set("$.a", 1);
            inner.Dispose();
            inner.Dispose();
            changes().Should().Be(0);
        }

        changes().Should().Be(1);
    }

    [Fact]
    public void A_live_host_draws_one_frame_per_change_not_per_write()
    {
        var path = Path.Combine(Path.GetTempPath(), "strata-frames-" + Guid.NewGuid().ToString("N") + ".css");
        File.WriteAllText(path, "Text { color: white; }");
        try
        {
            var writer = new StringWriter();
            var console = AnsiConsole.Create(new AnsiConsoleSettings
            {
                Ansi = AnsiSupport.No,
                ColorSystem = ColorSystemSupport.NoColors,
                Out = new AnsiConsoleOutput(writer),
            });
            var store = StrataStore.FromJson("""{ "v": "frame-a", "w": 0 }""");
            var root = new StrataElement("Text", attributes: new Dictionary<string, object?> { ["bind-text"] = "$.v" });
            using var host = StrataLiveHost.Attach(root, path, store, console);
            var afterFirstFrame = writer.ToString().Length;

            store.Set("$.v", "frame-a");
            writer.ToString().Length.Should().Be(afterFirstFrame, "an unchanged value draws nothing");

            using (store.Batch())
            {
                store.Set("$.v", "frame-b");
                store.Set("$.w", 1);
            }

            var text = writer.ToString();
            text.Split("frame-b").Length.Should().Be(2, "two writes in one batch draw one frame");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void A_date_is_stored_as_iso_8601_text()
    {
        var store = StrataStore.FromJson("{}");
        var when = new DateTime(2026, 12, 2, 1, 2, 3, DateTimeKind.Utc);

        store.Set("$.at", when);

        store.State["at"]!.GetValue<string>().Should().Be("2026-12-02T01:02:03.0000000Z");
    }

    [Fact]
    public void Arrays_and_hashtables_are_stored_as_json_arrays_and_objects()
    {
        var store = StrataStore.FromJson("{}");

        store.Set("$.list", new object[] { 1, "two", true });
        store.Set("$.map", new Hashtable { ["k"] = 1 });

        store.State["list"].Should().BeOfType<JsonArray>().Which.Count.Should().Be(3);
        store.State["map"]!["k"]!.GetValue<int>().Should().Be(1);
    }

    [Fact]
    public void A_json_node_from_another_document_is_copied()
    {
        var other = JsonNode.Parse("""{ "inner": { "x": 1 } }""")!;
        var store = StrataStore.FromJson("{}");

        store.Set("$.copy", other["inner"]);

        store.State["copy"]!["x"]!.GetValue<int>().Should().Be(1);
        other["inner"].Should().NotBeNull("the source document keeps its node");
    }

    [Fact]
    public void Update_StrataStore_stores_a_pscustomobject_as_an_object()
    {
        var result = ModuleRunner.Run("""
            $s = New-StrataStore @{}
            Update-StrataStore $s -Set '$.proc' -Value ([pscustomobject]@{ Name = 'pwsh'; Cpu = 3 })
            Update-StrataStore $s -Set '$.when' -Value (Get-Date '2026-12-02T00:00:00Z').ToUniversalTime()
            Update-StrataStore $s -Set '$.list' -Value @(1, 2)
            $s.State.ToJsonString()
            """);

        var state = JsonNode.Parse((string)result.Single().BaseObject)!;
        state["proc"]!["Name"]!.GetValue<string>().Should().Be("pwsh");
        state["when"]!.GetValue<string>().Should().StartWith("2026-12-02T00:00:00");
        state["list"]!.AsArray().Count.Should().Be(2);
    }
}
