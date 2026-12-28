using FluentAssertions;
using Strata.Dsl;
using Xunit;

namespace Strata.Dsl.Tests;

public sealed class StrataElementTests
{
    [Fact]
    public void Constructor_sets_kind_id_and_filters_blank_classes()
    {
        var el = new StrataElement("Stack", id: "root", classes: new[] { "a", "", "  ", "b" });

        el.Kind.Should().Be("Stack");
        el.Id.Should().Be("root");
        el.Classes.Should().BeEquivalentTo(new[] { "a", "b" });
        el.PseudoStates.Should().BeEmpty();
        el.Parent.Should().BeNull();
        el.Children.Should().BeEmpty();
        el.Underlying.Should().BeNull();
    }

    [Fact]
    public void TryGetAttribute_returns_value_on_hit_and_false_on_miss()
    {
        var attrs = new Dictionary<string, object?> { ["text"] = "hello" };
        var el = new StrataElement("Text", attributes: attrs);

        el.TryGetAttribute("text", out var hit).Should().BeTrue();
        hit.Should().Be("hello");
        el.TryGetAttribute("missing", out var miss).Should().BeFalse();
        miss.Should().BeNull();
    }

    [Fact]
    public void Add_appends_child_and_sets_its_parent()
    {
        var parent = new StrataElement("Stack");
        var child = new StrataElement("Text");

        var returned = parent.Add(child);

        returned.Should().BeSameAs(parent);
        parent.Children.Should().ContainSingle().Which.Should().BeSameAs(child);
        child.Parent.Should().BeSameAs(parent);
    }

    [Fact]
    public void Identity_is_reference_based()
    {
        var a = new StrataElement("Text");
        var b = new StrataElement("Text");

        a.Equals(a).Should().BeTrue();
        a.Equals(b).Should().BeFalse();
        a.GetHashCode().Should().NotBe(b.GetHashCode());
    }

    [Fact]
    public void Add_moves_a_child_that_already_has_a_parent()
    {
        var oldParent = new StrataElement("Old");
        var newParent = new StrataElement("New");
        var child = new StrataElement("Text");
        oldParent.Add(child);

        newParent.Add(child);

        oldParent.Children.Should().BeEmpty("a child is listed under one parent only");
        newParent.Children.Should().ContainSingle().Which.Should().BeSameAs(child);
        child.Parent.Should().BeSameAs(newParent);
    }

    [Fact]
    public void Adding_an_existing_child_again_moves_it_to_the_end()
    {
        var parent = new StrataElement("Stack");
        var a = new StrataElement("A");
        var b = new StrataElement("B");
        parent.Add(a).Add(b);

        parent.Add(a);

        parent.Children.Should().Equal(b, a);
    }

    [Fact]
    public void A_move_is_journaled_as_a_removal_and_an_insertion()
    {
        var root = new StrataElement("Root");
        var from = new StrataElement("From");
        var to = new StrataElement("To");
        var child = new StrataElement("Text");
        root.Add(from).Add(to);
        from.Add(child);
        root.TakeChanges();

        to.Add(child);

        root.TakeChanges().Should().Equal(
            new TreeChange.Removed(child),
            new TreeChange.Inserted(child, null));
    }

    [Fact]
    public void Adding_an_element_under_itself_or_a_descendant_throws()
    {
        var root = new StrataElement("Root");
        var mid = new StrataElement("Mid");
        root.Add(mid);

        var self = () => root.Add(root);
        var ancestor = () => mid.Add(root);

        self.Should().Throw<InvalidOperationException>();
        ancestor.Should().Throw<InvalidOperationException>();
        root.Parent.Should().BeNull();
        mid.Children.Should().BeEmpty();
    }
}
