namespace Strata.Css;

/// <summary>
/// An <see cref="ISelector"/> produced from a single CSS-subset selector source string
/// (no commas — comma-separated selector lists are split at the stylesheet level).
/// </summary>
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

    /// <summary>The original selector source for diagnostics.</summary>
    public string Source => _source;

    /// <inheritdoc/>
    /// <remarks>The keys are the subject compound's own type, id and classes (a pseudo-class such
    /// as <c>:is()</c> only narrows further, so it is ignored). The reach is recomputed on each
    /// access, because a pseudo-class registered after parsing changes what the selector
    /// reads.</remarks>
    public SelectorSummary Summary
    {
        get
        {
            var subject = _compiled.Parts[0];
            var kind = subject.IsUniversal ? null : subject.Kind;
            return new SelectorSummary(kind, subject.Id, subject.Classes, ReachOf(_compiled, _pseudos));
        }
    }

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
            foreach (var pseudo in part.Pseudos)
            {
                reach |= pseudo switch
                {
                    SimplePseudo sp => pseudos is PseudoClassRegistry registry
                        ? registry.ReachOf(sp.Name)
                        : SelectorReach.Unbounded,
                    NthChildPseudo => SelectorReach.SiblingPosition,
                    NotPseudo np => ReachOf(np.Inner, pseudos),
                    IsPseudo ip => ReachOf(ip.Inner, pseudos),
                    WherePseudo wp => ReachOf(wp.Inner, pseudos),

                    // :has() reads descendants or later siblings: a change below or after a node
                    // can change whether an ancestor or earlier sibling matches.
                    _ => SelectorReach.Unbounded,
                };
            }
        }

        return reach;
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

    /// <inheritdoc/>
    public bool Matches(ITreeNode node, out MatchContext context)
    {
        ArgumentNullException.ThrowIfNull(node);
        context = MatchContext.Empty;
        return SelectorMatcher.Matches(_compiled, node, _pseudos);
    }

    /// <inheritdoc/>
    /// <remarks>Pre-order, document order. The walk is iterative, so tree depth is unbounded;
    /// the tree must not change shape while the result is being enumerated.</remarks>
    public IEnumerable<Match> Find(ITreeNode root)
    {
        ArgumentNullException.ThrowIfNull(root);
        return FindIterator(root);
    }

    private IEnumerable<Match> FindIterator(ITreeNode root)
    {
        // An iterator's body runs in pieces on the caller's thread, so a TreeQueryScope cannot
        // span it safely (the caller may interleave other queries). Sibling lookups fall back
        // to walking the parent, which is correct; a cascade opens a scope for the fast path.
        var pending = new Stack<IEnumerator<ITreeNode>>();
        if (Matches(root, out var rootContext))
        {
            yield return new Match(root, rootContext);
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
                if (Matches(node, out var context))
                {
                    yield return new Match(node, context);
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
    }
}

/// <summary>The CSS subset <see cref="ISelectorLanguage"/>.</summary>
public sealed class CssSelectorLanguage : ISelectorLanguage
{
    private readonly IPseudoClassRegistry _pseudos;

    /// <summary>Create a language using the default pseudo-class registry.</summary>
    public CssSelectorLanguage()
        : this(PseudoClassRegistry.CreateDefault())
    {
    }

    /// <summary>Create a language using a caller-supplied pseudo-class registry.</summary>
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

    /// <summary>Split a selector list at top-level commas, keeping each item's offset.</summary>
    internal static List<(string Text, int Offset)> SplitList(string source)
    {
        var parts = new List<(string, int)>();
        var depth = 0;
        var start = 0;
        for (var i = 0; i < source.Length; i++)
        {
            switch (source[i])
            {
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

        while (end > start && char.IsWhiteSpace(source[end - 1]))
        {
            end--;
        }

        return (source[start..end], start);
    }

    private static string[] SplitTopLevelCommas(string source)
        => SplitList(source).Select(p => p.Text).ToArray();
}
