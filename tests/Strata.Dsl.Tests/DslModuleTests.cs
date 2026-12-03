using System.Collections.ObjectModel;
using System.Management.Automation;
using FluentAssertions;
using Strata.Dsl;
using Xunit;

namespace Strata.Dsl.Tests;

public sealed class DslModuleTests
{
    private static Collection<PSObject> Run(string script) => ModuleRunner.Run(script);

    private static StrataElement Single(Collection<PSObject> result)
        => result.Should().ContainSingle().Subject.BaseObject.Should().BeOfType<StrataElement>().Subject;

    [Fact]
    public void Stack_with_text_children_builds_typed_tree()
    {
        var root = Single(Run("Stack -Class 'a b' { Text 'x'; Text 'y' }"));

        root.Kind.Should().Be("Stack");
        root.Classes.Should().BeEquivalentTo(new[] { "a", "b" });

        var kids = root.Children.Cast<StrataElement>().ToList();
        kids.Should().HaveCount(2);
        kids[0].Kind.Should().Be("Text");
        kids[0].TryGetAttribute("text", out var t0).Should().BeTrue();
        t0.Should().Be("x");
        kids[1].TryGetAttribute("text", out var t1).Should().BeTrue();
        t1.Should().Be("y");
    }

    [Fact]
    public void Element_escape_hatch_builds_arbitrary_kind()
    {
        Single(Run("Element -Kind 'Gauge' -Id 'g1'")).Kind.Should().Be("Gauge");
    }

    [Fact]
    public void Nested_card_inside_stack_sets_parent_chain()
    {
        var root = Single(Run("Stack { Card -Class 'host' { Text 'google.com' } }"));

        var card = root.Children.Cast<StrataElement>().Should().ContainSingle().Subject;
        card.Kind.Should().Be("Card");
        card.Parent.Should().BeSameAs(root);

        var text = card.Children.Cast<StrataElement>().Should().ContainSingle().Subject;
        text.Kind.Should().Be("Text");
        text.Parent.Should().BeSameAs(card);
    }

    [Fact]
    public void ShowStrataView_renders_layout_without_error()
    {
        var cssPath = Path.Combine(Path.GetTempPath(), "strata-show-" + Guid.NewGuid().ToString("N") + ".css");
        File.WriteAllText(cssPath, "Text { color: white; }");
        try
        {
            var escaped = cssPath.Replace("\\", "\\\\");
            var act = () => Run($"Stack {{ Text 'Ping Monitor' }} | Show-StrataView -Stylesheet '{escaped}'");
            act.Should().NotThrow();
        }
        finally
        {
            File.Delete(cssPath);
        }
    }

    [Fact]
    public void Module_exports_strata_prefixed_commands_and_not_show_styled()
    {
        // ps-bash ships its own Show-Styled/Format-Styled; the module's render command is
        // Show-StrataView so importing both never shadows one with the other.
        var names = Run("(Get-Module Strata.PowerShell).ExportedFunctions.Keys | Sort-Object")
            .Select(o => (string)o.BaseObject).ToList();

        names.Should().BeEquivalentTo(
            "Button", "Card", "Element", "Graph", "List", "New-StrataStore", "Register-StrataCommand",
            "Show-StrataApp", "Show-StrataView", "Stack", "Start-StrataApp", "Text", "TextField",
            "Update-StrataStore");
        names.Where(n => n.Contains('-', StringComparison.Ordinal))
            .Should().OnlyContain(n => n.Split('-', 2)[1].StartsWith("Strata", StringComparison.Ordinal));
    }

    [Fact]
    public void Module_manifest_requires_pwsh_7_4_core()
    {
        var manifest = Run("Import-PowerShellDataFile (Join-Path (Get-Module Strata.PowerShell).ModuleBase 'Strata.PowerShell.psd1')")
            .Should().ContainSingle().Subject.BaseObject.Should().BeAssignableTo<System.Collections.Hashtable>().Subject;

        manifest["PowerShellVersion"].Should().Be("7.4");
        ((object[])manifest["CompatiblePSEditions"]!).Should().Equal("Core");
        ((object[])manifest["NestedModules"]!).Should().Equal("Strata.PowerShell.dll");
    }
}
