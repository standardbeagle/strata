namespace Strata.Css.Tests;

using Strata.Core;
using Strata.Core.Tests.TestFixtures;

public sealed class TypedPredicateTests
{
    static TypedPredicateTests()
    {
        // [expr] evaluation is opt-in (reflection-based, not trim-safe). Enable it for
        // the test run. Trim analyzer is disabled in the test csproj so this is clean.
        CssPredicates.Enable();
    }

    private sealed record Process(int Id, string Name, double Cpu, int Threads);

    private static readonly CssSelectorLanguage Css = new();

    private static bool Match(string selector, object underlying)
    {
        var node = new ProcessNode("Process", underlying);
        return Css.Parse(selector).Matches(node, out _);
    }

    /// <summary>TestNode variant that exposes a real underlying typed object.</summary>
    private sealed class ProcessNode(string kind, object underlying) : ITreeNode
    {
        public string Kind { get; } = kind;

        public string? Id => null;

        public IReadOnlySet<string> Classes { get; } = new HashSet<string>();

        public IReadOnlySet<string> PseudoStates { get; } = new HashSet<string>();

        public ITreeNode? Parent => null;

        public IEnumerable<ITreeNode> Children => Array.Empty<ITreeNode>();

        public object? Underlying { get; } = underlying;

        public bool TryGetAttribute(string name, out object? value)
        {
            value = null;
            return false;
        }
    }

    [Fact]
    public void Numeric_comparison_matches_underlying()
    {
        var hot = new Process(1, "chrome", 64.0, 32);
        var cold = new Process(2, "init", 0.1, 1);

        Match("Process[Cpu > 50]", hot).Should().BeTrue();
        Match("Process[Cpu > 50]", cold).Should().BeFalse();
    }

    [Fact]
    public void String_method_call_works()
    {
        var chrome = new Process(1, "chrome", 64.0, 32);
        var init = new Process(2, "init", 0.1, 1);

        Match("Process[Name.StartsWith(\"chr\")]", chrome).Should().BeTrue();
        Match("Process[Name.StartsWith(\"chr\")]", init).Should().BeFalse();
    }

    [Fact]
    public void Compound_predicate_with_and_or_works()
    {
        var p = new Process(1, "chrome", 64.0, 32);

        Match("Process[Cpu > 50 and Threads > 10]", p).Should().BeTrue();
        Match("Process[Cpu > 100 or Threads > 10]", p).Should().BeTrue();
        Match("Process[Cpu > 100 and Threads > 10]", p).Should().BeFalse();
    }

    [Fact]
    public void Simple_attribute_form_is_preferred_when_pattern_matches()
    {
        // The simple form has no operators beyond = ^= $= *=, so [Name=\"chrome\"] must
        // stay an AttributeMatcher path, not a typed predicate.
        var sel = Css.Parse("Process[Name=\"chrome\"]");
        sel.Specificity.Should().Be(new Specificity(0, 1, 1));
    }

    [Fact]
    public void Typed_predicate_specificity_counts_as_B()
    {
        // Process[Cpu > 50] → kind=C, predicate=B → (0,1,1)
        Css.Parse("Process[Cpu > 50]").Specificity.Should().Be(new Specificity(0, 1, 1));
    }

    [Fact]
    public void Typed_predicate_against_missing_property_does_not_match()
    {
        // Before: MissingMemberException out of Matches, and so out of a cascade, for any node
        // whose underlying type lacks the member (one selector meets many types).
        var p = new Process(1, "x", 0, 0);
        Match("Process[NoSuchProp > 0]", p).Should().BeFalse();
        Match("Process[not (NoSuchProp > 0)]", p).Should().BeFalse();
    }

    private sealed class Handle
    {
        public static int Killed;

        public bool Kill()
        {
            Interlocked.Increment(ref Killed);
            return true;
        }
    }

    private sealed record Owned(string Name, Handle Handle, object Text, double Cpu);

    [Theory]
    [InlineData("Process[Handle.Kill()]")]
    [InlineData("Process[Handle.Kill() == true]")]
    [InlineData("Process[not Handle.Kill()]")]
    [InlineData("Process[Name.GetType().Name == \"String\"]")]
    [InlineData("Process[Name.GetType().Assembly.GetType(\"System.Environment\") != null]")]
    [InlineData("Process[Name.PadLeft(2000000000).Length > 0]")]
    [InlineData("Process[Name.Replace(\"c\", Name).Replace(\"c\", Name).Length > 0]")]
    [InlineData("Process[Cpu.ToString(\"D999999999\") != null]")]
    public void An_untrusted_predicate_cannot_call_methods_that_act_on_the_host(string selector)
    {
        // Before: any public instance method of the underlying object (and of whatever its
        // members return) could be called from a stylesheet: Process.Kill(), GetType() into
        // reflection, or a 4 GB PadLeft.
        var before = Handle.Killed;
        var p = new Owned("chrome", new Handle(), "t", 64);

        Match(selector, p).Should().BeFalse();
        Handle.Killed.Should().Be(before);
    }

    [Theory]
    [InlineData("Process[Name.ToUpper() == \"CHROME\"]")]
    [InlineData("Process[Name.Substring(0, 3) == \"chr\"]")]
    [InlineData("Process[Name.Trim().EndsWith(\"me\")]")]
    [InlineData("Process[Name.IndexOf(\"r\") == 2]")]
    [InlineData("Process[Cpu.ToString() == \"64\"]")]
    [InlineData("Process[Cpu.CompareTo(10.5) > 0]")]
    [InlineData("Process[Handle.Equals(Handle)]")]
    public void Pure_methods_stay_callable(string selector)
        => Match(selector, new Owned("chrome", new Handle(), "t", 64)).Should().BeTrue();

    [Theory]
    [InlineData("Process[Text > 5]")]
    [InlineData("Process[Name > 5]")]
    [InlineData("Process[Name.Substring(99) == \"x\"]")]
    [InlineData("Process[Missing.Deeper.Still == 1]")]
    public void Data_that_cannot_be_evaluated_does_not_match_instead_of_throwing(string selector)
        => Match(selector, new Owned("chrome", new Handle(), "not a number", 64)).Should().BeFalse();

    private static readonly string[] PredicateCorpus =
    [
        "Process[Cpu > 50]", "Process[Cpu > 50 and Threads > 10]", "Process[Name.StartsWith(\"chr\")]",
        "Process[not (Cpu <= 1.5) or Name == 'x']", "Process[Name.Substring(1, 2).ToLower() != null]",
        "Process[((Cpu > 1)) and not not true]", "Process[Id == -2147483648 or Id == 99999999999]",
        "Process[Name.Contains(\"a\\\"b\")]",
    ];

    [Theory]
    [InlineData(21)]
    [InlineData(22)]
    public void Mutated_predicates_parse_or_throw_CssParseException_and_evaluate_without_throwing(int seed)
    {
        var p = new Process(1, "chrome", 64.0, 32);
        foreach (var input in Fuzz.Mutants(seed, PredicateCorpus, 2_500))
        {
            ISelector selector;
            try
            {
                selector = Css.Parse(input);
            }
            catch (CssParseException)
            {
                continue;
            }
            catch (Exception ex)
            {
                throw new Xunit.Sdk.XunitException($"Parse({Fuzz.Show(input)}) threw {ex}");
            }

            try
            {
                selector.Matches(new ProcessNode("Process", p), out _);
            }
            catch (Exception ex)
            {
                throw new Xunit.Sdk.XunitException($"Matching {Fuzz.Show(input)} threw {ex}");
            }
        }
    }

    [Theory]
    [InlineData("(", ")")]
    [InlineData("not ", "")]
    [InlineData("not (", ")")]
    [InlineData("Name.Substring(0, ", ")")]
    [InlineData("Cpu > 1 and ", "")]
    [InlineData("Name.Trim().", "")]
    public void Deep_predicates_are_rejected_at_parse_time_not_overflowed(string open, string close)
    {
        Fuzz.OnSmallStack(() =>
        {
            var p = new Process(1, "chrome", 64.0, 32);
            Css.Parse("Process[" + Fuzz.Nest(open, "Cpu > 1", close, 100) + "]").Matches(new ProcessNode("Process", p), out _);
            foreach (var depth in new[] { 300, 100_000 })
            {
                Action act = () => Css.Parse("Process[" + Fuzz.Nest(open, "Cpu > 1", close, depth) + "]");
                act.Should().Throw<CssParseException>();
            }
        });
    }

    [Theory]
    [InlineData("list[ChildNodes.Count == 1]")]
    [InlineData("list[ChildCount == 1 and true]")]
    [InlineData("list:not([ChildNodes.Count == 2])")]
    [InlineData("list[ChildCount < 2]")] // a native comparison, read by reflection: no such attribute
    public void An_update_re_tests_a_predicate_that_reads_the_child_list(string selector)
    {
        // Before: the summary said the selector read only its own node, so inserting a child did
        // not re-cascade the parent and it kept a rule a fresh Compute drops.
        var list = new TestNode("list");
        list.Add(new TestNode("item"));
        var sheet = new Stylesheet([new Rule(Css.Parse(selector), [], 0)], version: 1);
        var engine = new Cascade(new PropertyRegistry());
        var prior = engine.Compute(list, sheet);
        prior.GetMatchedRules(list).Should().ContainSingle();

        var updated = engine.Update(prior, [list.Insert(1, new TestNode("item"))]);

        engine.Compute(list, sheet).GetMatchedRules(list).Should().BeEmpty();
        updated.GetMatchedRules(list).Should().BeEmpty();
    }

    private sealed record Numbers(sbyte S8, byte U8, short S16, ushort U16, int S32, uint U32, long S64, ulong U64, decimal Dec, double Dbl, string Text);

    private static readonly Numbers Fives = new(5, 5, 5, 5, 5, 5, 5, 5, 5m, 5, "5");

    [Theory]
    [InlineData("S8")]
    [InlineData("U8")]
    [InlineData("S16")]
    [InlineData("U16")]
    [InlineData("S32")]
    [InlineData("U32")]
    [InlineData("S64")]
    [InlineData("U64")]
    [InlineData("Dec")]
    [InlineData("Dbl")]
    public void Every_clr_numeric_type_compares_by_value(string property)
    {
        // Before: sbyte, ushort, uint and ulong were no numbers here, so '==' compared a boxed
        // UInt32 with a boxed Int32 and '>' did not match at all.
        Match($"Process[{property} == 5]", Fives).Should().BeTrue();
        Match($"Process[{property} != 5]", Fives).Should().BeFalse();
        Match($"Process[{property} > 4 and {property} >= 5 and {property} < 5.5 and {property} <= 5]", Fives).Should().BeTrue();
        Match($"Process[{property} > 5 or {property} < 5]", Fives).Should().BeFalse();
        Match($"Process[{property} == U32 and U64 == {property}]", Fives).Should().BeTrue();
    }

    [Theory]
    [InlineData("Process[S64 == 9007199254740992]", false)]
    [InlineData("Process[S64 == 9007199254740993]", true)]
    [InlineData("Process[S64 > 9007199254740992]", true)] // a native comparison, read by reflection
    [InlineData("Process[S64 > 9007199254740992 and true]", true)]
    [InlineData("Process[Text > 9007199254740992 and true]", true)]
    [InlineData("Process[U64 == 18446744073709551615]", false)]
    [InlineData("Process[U64 == 18446744073709551614]", true)]
    [InlineData("Process[U64 < 18446744073709551615 and U64 > S64]", true)]
    [InlineData("Process[Dec == S64]", false)]
    public void Typed_comparisons_of_integers_and_decimals_are_exact(string selector, bool expected)
    {
        // Before: both sides were converted to double, which cannot tell 2^53 + 1 from 2^53.
        var numbers = Fives with
        {
            S64 = 9007199254740993, U64 = ulong.MaxValue - 1, Dec = 9007199254740992m, Text = "9007199254740993",
        };
        Match(selector, numbers).Should().Be(expected);
    }

    [Theory]
    [InlineData("S8")]
    [InlineData("U8")]
    [InlineData("S16")]
    [InlineData("U16")]
    [InlineData("S32")]
    [InlineData("U32")]
    [InlineData("S64")]
    [InlineData("U64")]
    [InlineData("Dec")]
    [InlineData("Dbl")]
    public void Zero_is_false_whatever_its_type(string property)
    {
        // Before: only for int, long and double.
        Match($"Process[{property} and true]", Fives).Should().BeTrue();
        Match($"Process[{property} and true]", new Numbers(0, 0, 0, 0, 0, 0, 0, 0, 0m, 0, "")).Should().BeFalse();
    }

    private sealed record Lettered(string Name, char Letter);

    [Theory]
    [InlineData("Process[Name.Contains(\"a\") and Name.Contains(Letter)]")]
    [InlineData("Process[Name.Contains(Letter) and Name.Contains(\"a\")]")]
    [InlineData("Process[Name.IndexOf(\"c\") == 2 and Name.IndexOf(Letter) == 1]")]
    public void Calls_of_one_method_with_different_argument_types_each_find_their_overload(string selector)
    {
        // Before: the overload found for the first call was reused for the second, which then
        // threw on its argument, so the predicate did not match.
        Match(selector, new Lettered("abc", 'b')).Should().BeTrue();
    }
}
