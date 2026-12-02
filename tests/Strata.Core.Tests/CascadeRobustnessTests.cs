namespace Strata.Core.Tests;

using Strata.Core.Tests.TestFixtures;

/// <summary>
/// Cascade behaviour found wrong by the 2026-11 evaluation: duplicate declarations inside one
/// rule, and trees deep enough to overflow a recursive walk.
/// </summary>
public sealed class CascadeRobustnessTests
{
    private static PropertyRegistry NewRegistry()
    {
        var props = new PropertyRegistry();
        props.Register(new StringPropertyDescriptor("color", initial: "black", inherits: true));
        return props;
    }

    private static Declaration Decl(string property, string value, bool important = false)
        => new(property, new StringValue(value), important);

    [Fact]
    public void Later_declaration_in_the_same_rule_wins()
    {
        // CSS Cascade 4 §6.1: of two declarations with the same origin, specificity and rule,
        // the one that appears later in the block wins.
        var root = new TestNode("A");
        var sheet = new Stylesheet(
            new IRule[]
            {
                new Rule(new KindSelector("A", new Specificity(0, 0, 1)),
                    new[] { Decl("color", "red"), Decl("color", "blue") }, 0),
            },
            version: 1);

        new Cascade(NewRegistry()).Compute(root, sheet)
            .GetComputed<StringValue>(root, "color").Text.Should().Be("blue");
    }

    [Fact]
    public void Important_declaration_beats_a_later_normal_one_in_the_same_rule()
    {
        var root = new TestNode("A");
        var sheet = new Stylesheet(
            new IRule[]
            {
                new Rule(new KindSelector("A", new Specificity(0, 0, 1)),
                    new[] { Decl("color", "red", important: true), Decl("color", "blue") }, 0),
            },
            version: 1);

        new Cascade(NewRegistry()).Compute(root, sheet)
            .GetComputed<StringValue>(root, "color").Text.Should().Be("red");
    }

    [Fact]
    public void Very_deep_tree_does_not_overflow_the_stack()
    {
        // A recursive walk dies with an uncatchable StackOverflowException long before this
        // depth on a 256 KB thread; the cascade must walk the tree iteratively.
        const int depth = 100_000;
        var root = new TestNode("N");
        var cursor = root;
        for (var i = 0; i < depth; i++)
        {
            var child = new TestNode("N");
            cursor.Add(child);
            cursor = child;
        }

        var sheet = new Stylesheet(
            new IRule[] { new Rule(new KindSelector("N", new Specificity(0, 0, 1)), new[] { Decl("color", "red") }, 0) },
            version: 1);

        string? leafColor = null;
        var thread = new Thread(
            () => leafColor = new Cascade(NewRegistry()).Compute(root, sheet)
                .GetComputed<StringValue>(cursor, "color").Text,
            maxStackSize: 256 * 1024);
        thread.Start();
        thread.Join();

        leafColor.Should().Be("red");
    }
}
