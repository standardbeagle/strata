namespace Strata.Css;

/// <summary>
/// An <see cref="ISelector"/> produced from a single CSS-subset selector source string
/// (no commas — comma-separated selector lists are split at the stylesheet level).
/// Create one with <see cref="CssSelectorLanguage.Parse"/> or <see cref="CssSelectorLanguage.ParseList"/>.
/// </summary>
/// <remarks>
/// A selector is immutable and may match on several threads at once, provided its
/// pseudo-class registry is not being changed meanwhile and the predicates registered in it are
/// themselves thread-safe. It produces no captures: every match's
/// <see cref="MatchContext"/> is <see cref="MatchContext.Empty"/>.
/// </remarks>
public sealed class CssSelector : ISelector, ISummarizedSelector
{
    private readonly ComplexSelector _compiled;
    private readonly IPseudoClassRegistry _pseudos;
    private readonly string _source;

    internal CssSelector(string source, ComplexSelector compiled, IPseudoClassRegistry pseudos)
    {
        _source = source;
        _compiled = compiled;
        _pseudos = pseudos;
    }

    /// <inheritdoc/>
    public Specificity Specificity => _compiled.Specificity;

    /// <summary>The selector text this selector was parsed from, as given.</summary>
    public string Source => _source;

    /// <inheritdoc/>
    /// <remarks>The keys are the subject compound's own type, id and classes (a pseudo-class such
    /// as <c>:is()</c> only narrows further, so it is ignored). A pseudo-class registered after
    /// parsing changes what the selector reads, so the summary is rebuilt whenever the
    /// <see cref="PseudoClassRegistry"/> it was parsed with has changed since the last access (the
    /// cascade asks on every update).</remarks>
    public SelectorSummary Summary
    {
        get
        {
            var version = _pseudos is PseudoClassRegistry registry ? registry.Version : 0;
            if (_summary is { } cached && cached.Version == version)
            {
                return cached.Summary;
            }

            var subject = _compiled.Parts[0];
            var kind = subject.IsUniversal ? null : subject.Kind;
            var structure = _structure ??= Structure(_compiled);
            var summary = new SelectorSummary(kind, subject.Id, subject.Classes, ReachOf(_compiled, _pseudos), structure.Paths, structure.Ancestors);

            // A registration racing this read leaves a summary tagged with the older version,
            // which the next read rebuilds.
            _summary = new CachedSummary(version, summary);
            return summary;
        }
    }

    private CachedSummary? _summary;

    private sealed record CachedSummary(int Version, SelectorSummary Summary);

    // The paths and ancestor keys depend only on the parsed selector, so they are built once
    // (a race builds equal copies; the reference write is atomic).
    private SelectorStructure? _structure;

    internal sealed record SelectorStructure(IReadOnlyList<SelectorPath>? Paths, IReadOnlyList<SelectorKeys> Ancestors);

    /// <summary>The dependency paths (see <see cref="SelectorSummary.Paths"/>) and required
    /// ancestor keys of a selector.</summary>
    internal static SelectorStructure Structure(ComplexSelector selector)
    {
        var paths = new List<SelectorPath>();
        var budget = MaxPathSteps;
        var described = CollectPaths(selector, subjectKeys: null, tail: Array.Empty<SelectorStep>(), paths, depth: 0, ref budget);

        // Parts[i + 1] is joined to Parts[i] by Combinators[i]. A compound to the left of a
        // descendant or child combinator is an ancestor of the compound to its right, which is
        // the subject or has the subject's ancestors among its own (a sibling of an ancestor
        // shares its parent), so it is an ancestor of the subject.
        var ancestors = new List<SelectorKeys>();
        var distinct = new HashSet<SelectorKeys>(); // a List.Contains here was O(compounds²)
        for (var i = 0; i < selector.Combinators.Length; i++)
        {
            if (selector.Combinators[i] is Combinator.Descendant or Combinator.Child)
            {
                var keys = KeysOf(selector.Parts[i + 1]);
                if (!keys.IsAny && distinct.Add(keys))
                {
                    ancestors.Add(keys);
                }
            }
        }

        return new SelectorStructure(described ? paths : null, ancestors);
    }

    // Beyond these a selector's paths are left undescribed (null), and an update falls back to
    // its reach: a selector of thousands of compounds would otherwise describe millions of steps.
    private const int MaxPathNesting = 32;
    private const int MaxPathSteps = 4096;

    // Add every path from a node the selector reads to its subject, followed by tail (the steps
    // from this selector's subject on to the outermost subject). subjectKeys, for a selector
    // nested in :is()/:not()/:where(), are the keys of the compound it sits in.
    private static bool CollectPaths(
        ComplexSelector selector,
        SelectorKeys? subjectKeys,
        IReadOnlyList<SelectorStep> tail,
        List<SelectorPath> into,
        int depth,
        ref int budget)
    {
        var parts = selector.Parts;
        var keys = new SelectorKeys[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            keys[i] = i == 0 && subjectKeys is not null ? subjectKeys : KeysOf(parts[i]);
        }

        // suffix[i]: the steps from Parts[i]'s node to the outermost subject.
        var suffix = new IReadOnlyList<SelectorStep>[parts.Length];
        suffix[0] = tail;
        for (var i = 1; i < parts.Length; i++)
        {
            var step = new SelectorStep(StepOf(selector.Combinators[i - 1]), keys[i - 1]);
            var steps = new SelectorStep[suffix[i - 1].Count + 1];
            steps[0] = step;
            for (var k = 0; k < suffix[i - 1].Count; k++)
            {
                steps[k + 1] = suffix[i - 1][k];
            }

            suffix[i] = steps;
            budget -= steps.Length;
            if (budget < 0)
            {
                return false;
            }

            into.Add(new SelectorPath(keys[i], steps, HoldsHas(parts[i]))); // the cascade's trie merges repeats
        }

        // A selector nested in a compound reads from that compound's node.
        for (var i = 0; i < parts.Length; i++)
        {
            foreach (var pseudo in parts[i].Pseudos)
            {
                var inner = pseudo switch
                {
                    NotPseudo np => np.Inner,
                    IsPseudo ip => ip.Inner,
                    WherePseudo wp => wp.Inner,
                    _ => null, // :has() is unbounded reach; the rest read only the node
                };
                if (inner is null)
                {
                    continue;
                }

                foreach (var s in inner)
                {
                    if (depth >= MaxPathNesting)
                    {
                        return false; // absurd nesting: leave the paths undescribed
                    }

                    if (!CollectPaths(s, keys[i], suffix[i], into, depth + 1, ref budget))
                    {
                        return false;
                    }
                }
            }
        }

        return true;
    }

    // Whether the compound's match reads below or after its node: it holds a :has(), directly or
    // on the subject of a selector nested in :is()/:not()/:where() (a :has() further left in a
    // nested selector sits on another compound, which has its own paths).
    private static bool HoldsHas(CompoundSelector compound)
    {
        foreach (var pseudo in compound.Pseudos)
        {
            var nested = pseudo switch
            {
                HasPseudo => null,
                NotPseudo np => np.Inner,
                IsPseudo ip => ip.Inner,
                WherePseudo wp => wp.Inner,
                _ => Array.Empty<ComplexSelector>(),
            };
            if (nested is null)
            {
                return true;
            }

            foreach (var s in nested)
            {
                if (HoldsHas(s.Parts[0]))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static SelectorCombinator StepOf(Combinator combinator) => combinator switch
    {
        Combinator.Descendant => SelectorCombinator.Descendant,
        Combinator.Child => SelectorCombinator.Child,
        Combinator.AdjacentSibling => SelectorCombinator.NextSibling,
        _ => SelectorCombinator.SubsequentSibling,
    };

    private static SelectorKeys KeysOf(CompoundSelector compound)
        => compound.IsAnchor
            ? SelectorKeys.Any
            : new SelectorKeys(compound.IsUniversal ? null : compound.Kind, compound.Id, compound.Classes);

    /// <summary>What a match of <paramref name="selector"/> reads besides the candidate's own state.</summary>
    internal static SelectorReach ReachOf(ComplexSelector selector, IPseudoClassRegistry pseudos)
    {
        var reach = SelectorReach.None;
        foreach (var combinator in selector.Combinators)
        {
            reach |= combinator is Combinator.Descendant or Combinator.Child
                ? SelectorReach.Ancestors
                : SelectorReach.PrecedingSiblings;
        }

        foreach (var part in selector.Parts)
        {
            // An [expr] predicate reads the object behind the node, and what that object reports
            // may follow from other nodes (a list's Count changes when a child is inserted), so
            // any change may change its answer. A numeric comparison is one too for a node that
            // lacks the attribute.
            if (part.TypedPredicates.Length > 0
                || (CssPredicates.IsEnabled && Array.Exists(part.Attributes, a => a.Fallback is not null)))
            {
                reach |= SelectorReach.Unbounded;
            }

            foreach (var pseudo in part.Pseudos)
            {
                reach |= pseudo switch
                {
                    SimplePseudo sp => pseudos is PseudoClassRegistry registry
                        ? registry.ReachOf(sp.Name)
                        : SelectorReach.Unbounded,
                    NthPseudo => SelectorReach.SiblingPosition,
                    NotPseudo np => ReachOf(np.Inner, pseudos),
                    IsPseudo ip => ReachOf(ip.Inner, pseudos),
                    WherePseudo wp => ReachOf(wp.Inner, pseudos),

                    // :has() reads descendants or later siblings: a change below or after a node
                    // can change whether an ancestor or earlier sibling matches.
                    HasPseudo hp => HasReach(hp.Inner, pseudos),
                    _ => SelectorReach.Unbounded,
                };
            }
        }

        return reach;
    }

    /// <summary>
    /// What a <c>:has()</c> reads: the anchor's descendants (a leading <c>&gt;</c> or descendant
    /// combinator) or its later siblings and their descendants (<c>+</c>, <c>~</c>). Every other
    /// combinator in a relative selector steps from a node in that region to another one in it (a
    /// sibling of a descendant is a descendant). It stays inside only while every compound reads
    /// just its own node, its position or child presence, or nests selectors that do the same, so
    /// anything else (a custom pseudo-class, <c>:is(.a .b)</c>, which reads ancestors) is
    /// <see cref="SelectorReach.Unbounded"/>.
    /// </summary>
    private static SelectorReach HasReach(ComplexSelector[] relatives, IPseudoClassRegistry pseudos)
    {
        var reach = SelectorReach.None;
        foreach (var relative in relatives)
        {
            reach |= relative.Combinators[^1] is Combinator.Descendant or Combinator.Child
                ? SelectorReach.Descendants
                : SelectorReach.FollowingSiblings;
            foreach (var part in relative.Parts)
            {
                if (!part.IsAnchor && !ReadsOnlyItsRegion(part, pseudos))
                {
                    return SelectorReach.Unbounded;
                }
            }
        }

        return reach;
    }

    // Whether a compound inside :has() reads nothing outside the :has() region: its own state, its
    // position among its siblings, whether it has children (all of which an insertion or removal,
    // which recomputes the tree, is the only way to change), or a nested selector that does the
    // same.
    private static bool ReadsOnlyItsRegion(CompoundSelector compound, IPseudoClassRegistry pseudos)
    {
        const SelectorReach Structural = SelectorReach.SiblingPosition | SelectorReach.ChildPresence;
        foreach (var pseudo in compound.Pseudos)
        {
            var contained = pseudo switch
            {
                SimplePseudo sp => pseudos is PseudoClassRegistry registry && (registry.ReachOf(sp.Name) & ~Structural) == 0,
                NthPseudo => true,
                NotPseudo np => SingleCompounds(np.Inner, pseudos),
                IsPseudo ip => SingleCompounds(ip.Inner, pseudos),
                WherePseudo wp => SingleCompounds(wp.Inner, pseudos),
                HasPseudo hp => (HasReach(hp.Inner, pseudos) & SelectorReach.Unbounded) == 0,
                _ => false,
            };
            if (!contained)
            {
                return false;
            }
        }

        return true;
    }

    private static bool SingleCompounds(ComplexSelector[] selectors, IPseudoClassRegistry pseudos)
    {
        foreach (var s in selectors)
        {
            if (s.Combinators.Length > 0 || !ReadsOnlyItsRegion(s.Parts[0], pseudos))
            {
                return false;
            }
        }

        return true;
    }

    private static SelectorReach ReachOf(ComplexSelector[] selectors, IPseudoClassRegistry pseudos)
    {
        var reach = SelectorReach.None;
        foreach (var s in selectors)
        {
            reach |= ReachOf(s, pseudos);
        }

        return reach;
    }

    internal ComplexSelector Compiled => _compiled;

    /// <summary>True when any compound uses an <c>[expr]</c> typed predicate.</summary>
    internal bool UsesTypedPredicates => FirstTypedPredicate(_compiled) is not null;

    /// <summary>The first <c>[expr]</c> typed predicate anywhere in the selector, or null.</summary>
    internal static TypedPredicate? FirstTypedPredicate(ComplexSelector selector)
    {
        foreach (var part in selector.Parts)
        {
            if (part.TypedPredicates.Length > 0)
            {
                return part.TypedPredicates[0];
            }

            foreach (var pseudo in part.Pseudos)
            {
                var inner = pseudo switch
                {
                    NotPseudo np => np.Inner,
                    IsPseudo ip => ip.Inner,
                    WherePseudo wp => wp.Inner,
                    HasPseudo hp => hp.Inner,
                    _ => Array.Empty<ComplexSelector>(),
                };
                foreach (var s in inner)
                {
                    if (FirstTypedPredicate(s) is { } found)
                    {
                        return found;
                    }
                }
            }
        }

        return null;
    }

    /// <summary>True when the selector uses <c>:has()</c> anywhere (memoised per call).</summary>
    private bool UsesHas => _usesHas ??= ContainsHas(_compiled);

    private bool? _usesHas;

    private static bool ContainsHas(ComplexSelector selector)
    {
        foreach (var part in selector.Parts)
        {
            foreach (var pseudo in part.Pseudos)
            {
                var inner = pseudo switch
                {
                    HasPseudo => null,
                    NotPseudo np => np.Inner,
                    IsPseudo ip => ip.Inner,
                    WherePseudo wp => wp.Inner,
                    _ => Array.Empty<ComplexSelector>(),
                };
                if (inner is null || inner.Any(ContainsHas))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <inheritdoc/>
    /// <exception cref="ArgumentNullException"><paramref name="node"/> is <see langword="null"/>.</exception>
    /// <remarks>Outside a <see cref="TreeQueryScope"/>, a selector that uses <c>:has()</c> opens
    /// one for the call, so <c>:has()</c> nested in <c>:has()</c> walks each subtree once per
    /// level instead of once per outer candidate. An exception thrown by a registered
    /// pseudo-class predicate propagates to the caller; an <c>[expr]</c> predicate that cannot be
    /// evaluated against the node does not match it.</remarks>
    public bool Matches(ITreeNode node, out MatchContext context)
    {
        ArgumentNullException.ThrowIfNull(node);
        context = MatchContext.Empty;
        if (TreeQueryScope.Current is null && UsesHas)
        {
            using (TreeQueryScope.Begin())
            {
                return SelectorMatcher.Matches(_compiled, node, _pseudos);
            }
        }

        return SelectorMatcher.Matches(_compiled, node, _pseudos);
    }

    /// <inheritdoc/>
    /// <remarks>Pre-order, document order. The walk is iterative, so tree depth is unbounded.
    /// The matches are found together, inside one <see cref="TreeQueryScope"/>, when the result
    /// is first enumerated (so sibling questions such as <c>:last-child</c> cost O(1) each, not a
    /// walk of the parent's children); the tree must not change shape while that runs.</remarks>
    /// <exception cref="ArgumentNullException"><paramref name="root"/> is <see langword="null"/>.</exception>
    public IEnumerable<Match> Find(ITreeNode root)
    {
        ArgumentNullException.ThrowIfNull(root);
        return FindIterator(root);
    }

    private IEnumerable<Match> FindIterator(ITreeNode root)
    {
        // An iterator's body runs in pieces on the caller's thread, so a TreeQueryScope must not
        // span a yield (the caller may change the tree or interleave other queries between
        // items). The whole walk runs inside one MoveNext instead: without a scope, every
        // sibling lookup walked the parent's children, O(n²) over n siblings.
        foreach (var match in FindAll(root))
        {
            yield return match;
        }
    }

    private List<Match> FindAll(ITreeNode root)
    {
        var found = new List<Match>();
        using var scope = TreeQueryScope.Begin();
        var pending = new Stack<IEnumerator<ITreeNode>>();
        if (SelectorMatcher.Matches(_compiled, root, _pseudos))
        {
            found.Add(new Match(root, MatchContext.Empty));
        }

        pending.Push(root.Children.GetEnumerator());
        try
        {
            while (pending.Count > 0)
            {
                var top = pending.Peek();
                if (!top.MoveNext())
                {
                    pending.Pop().Dispose();
                    continue;
                }

                var node = top.Current;
                if (SelectorMatcher.Matches(_compiled, node, _pseudos))
                {
                    found.Add(new Match(node, MatchContext.Empty));
                }

                pending.Push(node.Children.GetEnumerator());
            }
        }
        finally
        {
            while (pending.Count > 0)
            {
                pending.Pop().Dispose();
            }
        }

        return found;
    }
}

/// <summary>The CSS subset <see cref="ISelectorLanguage"/>.</summary>
/// <remarks>
/// Parsing keeps no state, so one instance may parse on several threads at once while its
/// pseudo-class registry is not being changed. Selectors it produces consult that registry when
/// they match, so a predicate registered later (for a name the selector already used) takes
/// effect without re-parsing.
/// </remarks>
public sealed class CssSelectorLanguage : ISelectorLanguage
{
    private readonly IPseudoClassRegistry _pseudos;

    /// <summary>Create a language using the default pseudo-class registry.</summary>
    public CssSelectorLanguage()
        : this(PseudoClassRegistry.CreateDefault())
    {
    }

    /// <summary>Create a language using a caller-supplied pseudo-class registry.</summary>
    /// <param name="pseudos">The registry selectors are checked against when parsed and
    /// consult when they match. It is kept, not copied.</param>
    /// <exception cref="ArgumentNullException"><paramref name="pseudos"/> is <see langword="null"/>.</exception>
    public CssSelectorLanguage(IPseudoClassRegistry pseudos)
    {
        ArgumentNullException.ThrowIfNull(pseudos);
        _pseudos = pseudos;
    }

    /// <inheritdoc/>
    public string Name => "css";

    /// <summary>The pseudo-class registry this language consults at match time.</summary>
    public IPseudoClassRegistry PseudoClasses => _pseudos;

    /// <inheritdoc/>
    /// <returns>A <see cref="CssSelector"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is <see langword="null"/>.</exception>
    /// <exception cref="CssParseException">The selector is not valid: a syntax error, a
    /// pseudo-class this language's registry does not know, or an <c>[expr]</c> predicate while
    /// <see cref="CssPredicates"/> is not enabled. The error carries the position, so nothing
    /// that parses can fail later at match time.</exception>
    public ISelector Parse(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        try
        {
            var selector = ParseUnlocated(source);
            if (!CssPredicates.IsEnabled && FirstTypedPredicate(selector) is { } predicate)
            {
                // Before, this threw on the first Matches call instead. A typo such as
                // [Name==x] or [CPU >= high] reads as an [expr] predicate, so the error belongs
                // here, with its position.
                throw SelectorParser.Error(
                    $"[{predicate.Expression}] is an [expr] predicate, which needs CssPredicates.Enable()",
                    predicate.Position);
            }

            return selector;
        }
        catch (SelectorSyntaxException ex)
        {
            var position = Math.Clamp(ex.Position, 0, source.Length);
            var (line, column) = new LineMap(source).Locate(position);
            var reason = CssExcerpt.ShortenQuoted(ex.Reason);
            var diagnostic = new CssDiagnostic(
                Source: null, line, column, position, source.Length - position,
                CssDiagnosticSeverity.Error, reason, Recovery: null);
            throw new CssParseException(
                diagnostic,
                $"{reason} at position {ex.Position} in selector '{CssExcerpt.Of(source)}'.");
        }
    }

    /// <summary>Parse, reporting errors as offsets into <paramref name="source"/>.</summary>
    internal CssSelector ParseUnlocated(string source)
    {
        var compiled = SelectorParser.Parse(source);
        CheckPseudoClasses(compiled);
        return new CssSelector(source, compiled, _pseudos);
    }

    private static TypedPredicate? FirstTypedPredicate(CssSelector selector)
        => CssSelector.FirstTypedPredicate(selector.Compiled);

    /// <summary>Reject unknown simple pseudo-classes now rather than throwing during a render.</summary>
    private void CheckPseudoClasses(ComplexSelector selector)
    {
        foreach (var part in selector.Parts)
        {
            foreach (var pseudo in part.Pseudos)
            {
                switch (pseudo)
                {
                    case SimplePseudo sp when !_pseudos.Contains(sp.Name):
                        throw SelectorParser.Error($"Unknown pseudo-class ':{sp.Name}'", sp.Position);
                    case NotPseudo np:
                        Array.ForEach(np.Inner, CheckPseudoClasses);
                        break;
                    case IsPseudo ip:
                        Array.ForEach(ip.Inner, CheckPseudoClasses);
                        break;
                    case WherePseudo wp:
                        Array.ForEach(wp.Inner, CheckPseudoClasses);
                        break;
                    case HasPseudo hp:
                        Array.ForEach(hp.Inner, CheckPseudoClasses);
                        break;
                }
            }
        }
    }

    /// <summary>
    /// Parse a comma-separated selector list, returning one <see cref="ISelector"/> per
    /// item. Use this to expand a CSS selector list into separate rules per spec §5.2.
    /// </summary>
    /// <param name="source">The selector list. Commas inside parentheses or brackets, and
    /// escaped commas, do not split it.</param>
    /// <returns>One selector per item, in order.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> is <see langword="null"/>.</exception>
    /// <exception cref="CssParseException">An item is not a valid selector (see
    /// <see cref="Parse"/>); its position is counted within that item.</exception>
    public IReadOnlyList<ISelector> ParseList(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var items = SplitTopLevelCommas(source);
        var result = new ISelector[items.Length];
        for (var i = 0; i < items.Length; i++)
        {
            result[i] = Parse(items[i]);
        }

        return result;
    }

    /// <summary>Split a selector list at top-level commas, keeping each item's offset. An escaped
    /// character (<c>.a\,b</c>, <c>.w\(1\)</c>) is part of a name and never a delimiter.</summary>
    internal static List<(string Text, int Offset)> SplitList(string source)
    {
        var parts = new List<(string, int)>();
        var depth = 0;
        var start = 0;
        for (var i = 0; i < source.Length; i++)
        {
            switch (source[i])
            {
                case '\\': i++; break;
                case '(': case '[': depth++; break;
                case ')': case ']': depth--; break;
                case '"': case '\'':
                    var quote = source[i];
                    for (i++; i < source.Length && source[i] != quote; i++)
                    {
                        if (source[i] == '\\')
                        {
                            i++;
                        }
                    }

                    break;
                case ',' when depth == 0:
                    parts.Add(Trimmed(source, start, i));
                    start = i + 1;
                    break;
            }
        }

        parts.Add(Trimmed(source, start, source.Length));
        return parts;
    }

    private static (string, int) Trimmed(string source, int start, int end)
    {
        while (start < end && char.IsWhiteSpace(source[start]))
        {
            start++;
        }

        while (end > start && char.IsWhiteSpace(source[end - 1]) && !IsEscaped(source, start, end - 1))
        {
            end--;
        }

        return (source[start..end], start);
    }

    /// <summary>Does an odd run of backslashes end just before <paramref name="i"/>?</summary>
    private static bool IsEscaped(string source, int start, int i)
    {
        var first = i;
        while (first > start && source[first - 1] == '\\')
        {
            first--;
        }

        return (i - first) % 2 == 1;
    }

    private static string[] SplitTopLevelCommas(string source)
        => SplitList(source).Select(p => p.Text).ToArray();
}
