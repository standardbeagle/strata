using System.Text;
using Strata.Core;

namespace Strata.Css;

/// <summary>
/// Parses a Strata-flavored CSS document into an <see cref="IStylesheet"/>.
/// </summary>
/// <remarks>
/// Grammar (informal):
/// <code>
/// stylesheet := ( rule | at-rule | comment )*
/// rule       := selector-list '{' declaration* '}'
/// declaration:= IDENT ':' value ( '!important' )? ';'
/// comment    := '/' '*' ... '*' '/'
/// </code>
/// <para><b>Error recovery follows CSS Syntax 3.</b> A problem drops only the smallest thing it
/// spoils and is reported as a <see cref="CssDiagnostic"/> in <see cref="CssParseResult.Diagnostics"/>,
/// with its source, line, column and extent:</para>
/// <list type="bullet">
/// <item>an unknown property, or a value its descriptor rejects, drops that declaration;</item>
/// <item>a declaration with no ':' or no value drops itself (up to the next ';');</item>
/// <item>an invalid selector — a syntax error, an unknown pseudo-class, or an <c>[expr]</c>
/// predicate while <see cref="CssPredicates"/> is off — drops the whole rule, even when only one
/// selector of a list is bad (as in CSS);</item>
/// <item>an at-rule (<c>@media</c>, <c>@import</c>, …) is skipped, block and all;</item>
/// <item>a rule still open at the end of the text is closed there; an unterminated comment
/// runs to the end of the text.</item>
/// </list>
/// <para>Comments are allowed anywhere whitespace is, including inside values. In a selector a
/// comment is not itself whitespace, as in CSS: <c>A/**/.b</c> is <c>A.b</c>, not <c>A .b</c>, and
/// two names with only a comment between them (<c>A/**/B</c>) are an error. Property names
/// are ASCII case-insensitive (looked up exactly first, then lower-cased). Values are passed,
/// comment-free and trimmed, to the <see cref="IPropertyDescriptor.Parse"/> of the
/// descriptor registered in the <see cref="IPropertyRegistry"/>. Within one rule a later
/// declaration of the same property overrides an earlier one, as in CSS.</para>
/// <para>The CSS-wide keywords <c>initial</c>, <c>inherit</c>, <c>unset</c> and <c>revert</c> are
/// accepted for every property without reaching its descriptor (a <see cref="CascadeKeywordValue"/>
/// the cascade resolves). A shorthand (<see cref="IShorthandPropertyDescriptor"/>, such as
/// <c>padding</c>) is stored as one declaration per longhand, in place.</para>
/// <para><b>Untrusted input.</b> Any text parses without throwing (outside
/// <see cref="CssParseOptions.Strict"/>): every problem is a diagnostic, at most
/// <see cref="MaxDiagnostics"/> (plus one saying the rest were not reported) per source. The work
/// is linear in the text, apart from the per-selector limits in <see cref="CssSelectorLanguage"/>.
/// A property descriptor's <see cref="IPropertyDescriptor.Parse"/> may throw
/// <see cref="FormatException"/>, <see cref="ArgumentException"/> or
/// <see cref="OverflowException"/> for a bad value; that is reported, and anything else it throws
/// is a bug in the descriptor and propagates.</para>
/// <para>With <see cref="CssParseOptions.Strict"/> the first problem throws a
/// <see cref="CssParseException"/> instead. A declaration of a property in
/// <see cref="CssParseOptions.IgnoredProperties"/> is dropped without a diagnostic.</para>
/// </remarks>
public sealed class CssStylesheetParser
{
    private readonly CssSelectorLanguage _selectors;
    private readonly IPropertyRegistry _properties;
    private readonly CssParseOptions _options;
    private readonly HashSet<string>? _ignored;

    /// <summary>
    /// The most diagnostics reported for one source; past it, one final diagnostic says the rest
    /// were not reported. Parsing (and recovery) continues to the end either way.
    /// </summary>
    public const int MaxDiagnostics = 1000;

    /// <summary>Create a stylesheet parser.</summary>
    /// <param name="selectors">The selector language each rule's selector is parsed with.</param>
    /// <param name="properties">The registry each declaration's property is looked up in. The
    /// parser reads it on every <c>Parse</c> call, so properties registered later are seen.</param>
    /// <param name="options">Parse options, or <see langword="null"/> for
    /// <see cref="CssParseOptions.Default"/> (error recovery, nothing ignored). The ignored-property
    /// set is copied here.</param>
    /// <exception cref="ArgumentNullException"><paramref name="selectors"/> or
    /// <paramref name="properties"/> is <see langword="null"/>.</exception>
    /// <remarks>A parser keeps no state between calls; one instance may parse on several threads
    /// at once if its registry is not being changed.</remarks>
    public CssStylesheetParser(CssSelectorLanguage selectors, IPropertyRegistry properties, CssParseOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(selectors);
        ArgumentNullException.ThrowIfNull(properties);
        _selectors = selectors;
        _properties = properties;
        _options = options ?? CssParseOptions.Default;
        _ignored = _options.IgnoredProperties is { Count: > 0 } ignored
            ? new HashSet<string>(ignored, StringComparer.OrdinalIgnoreCase)
            : null;
    }

    /// <summary>Parse one stylesheet text, recovering from errors and reporting each one.</summary>
    /// <param name="css">The CSS text.</param>
    /// <param name="sourceName">The name each diagnostic reports the text under (a file path, a
    /// label), or <see langword="null"/>.</param>
    /// <returns>The stylesheet and every problem found; call
    /// <see cref="CssParseResult.ThrowIfErrors"/> to treat any problem as fatal.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="css"/> is <see langword="null"/>.</exception>
    /// <exception cref="CssParseException">Only in <see cref="CssParseOptions.Strict"/> mode.</exception>
    public CssParseResult Parse(string css, string? sourceName = null)
    {
        ArgumentNullException.ThrowIfNull(css);
        return Parse(new[] { new CssSource(css, sourceName) });
    }

    /// <summary>
    /// Parse several stylesheet texts into one stylesheet, as the CSS cascade orders several
    /// sheets: a rule's order of appearance is its source's place in <paramref name="sources"/>,
    /// then its position in that source, so at equal specificity a later source wins.
    /// </summary>
    /// <remarks>Each source is parsed on its own: a rule left open at the end of one source
    /// closes there and cannot swallow the next, and each diagnostic names its source, with a
    /// line and column counted in it.</remarks>
    /// <param name="sources">The texts, in cascade order.</param>
    /// <returns>One stylesheet with the rules of every source, and every problem found. The
    /// stylesheet's <see cref="IStylesheet.Version"/> is its rule count.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="sources"/>, one of its elements, or
    /// an element's <see cref="CssSource.Text"/> is <see langword="null"/>.</exception>
    /// <exception cref="CssParseException">Only in <see cref="CssParseOptions.Strict"/> mode.</exception>
    public CssParseResult Parse(IEnumerable<CssSource> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        var rules = new List<IRule>();
        var diagnostics = new List<CssDiagnostic>();
        foreach (var source in sources)
        {
            ArgumentNullException.ThrowIfNull(source, nameof(sources));
            ArgumentNullException.ThrowIfNull(source.Text, nameof(sources));
            var run = new Run(this, source.Text, source.Name);
            run.ParseSheet(rules);
            diagnostics.AddRange(run.Diagnostics);
        }

        // Version is a hash-equivalent integer of the rule count + content order. Real
        // hot-reload callers re-construct the stylesheet from a newer source; the cascade
        // engine reads Version, not content.
        return new CssParseResult(new Stylesheet(rules, version: rules.Count), diagnostics);
    }

    /// <summary>One parse of one source text.</summary>
    private sealed class Run
    {
        private readonly CssStylesheetParser _owner;
        private readonly string _s;
        private readonly string? _name;
        private readonly List<CssDiagnostic> _diagnostics = new();
        private readonly HashSet<(int, string)> _reported = new();
        private LineMap? _lines;

        public Run(CssStylesheetParser owner, string source, string? name)
        {
            _owner = owner;
            _s = source;
            _name = name;
        }

        public IReadOnlyList<CssDiagnostic> Diagnostics => _diagnostics;

        /// <summary>Append this source's rules to <paramref name="rules"/>, numbered after those already there.</summary>
        public void ParseSheet(List<IRule> rules)
        {
            var order = rules.Count;
            var i = 0;

            while (true)
            {
                SkipTrivia(ref i);
                if (i >= _s.Length)
                {
                    break;
                }

                switch (_s[i])
                {
                    case '@':
                        SkipAtRule(ref i);
                        continue;
                    case '}':
                        Report(i, 1, "Unexpected '}'", "it was ignored");
                        i++;
                        continue;
                    case ';':
                        Report(i, 1, "Unexpected ';'", "it was ignored");
                        i++;
                        continue;
                }

                var preludeStart = i;
                var open = ScanTo(i, stopAtOpenBrace: true, stopAtSemicolon: false, stopAtCloseBrace: true);
                if (open >= _s.Length)
                {
                    Report(preludeStart, open - preludeStart, "Expected '{' after the selector", "the text was ignored");
                    break;
                }

                if (_s[open] == '}')
                {
                    Report(preludeStart, open + 1 - preludeStart, "Expected '{' after the selector", "the text up to '}' was ignored");
                    i = open + 1;
                    continue;
                }

                var close = MatchingBrace(open);
                int bodyEnd;
                if (close >= _s.Length)
                {
                    Report(open, 1, "Rule is not closed: a '}' is missing", "the rule was closed at the end of the text");
                    bodyEnd = _s.Length;
                    i = _s.Length;
                }
                else
                {
                    bodyEnd = close;
                    i = close + 1;
                }

                var selectors = ParseSelectors(preludeStart, open);
                var declarations = ParseDeclarations(open + 1, bodyEnd);
                if (selectors is null)
                {
                    continue;
                }

                // Per spec §5.2: each comma-separated selector becomes its own rule with the
                // same declaration block but its own SourceOrder and Specificity.
                foreach (var sel in selectors)
                {
                    rules.Add(new Rule(sel, declarations, order++));
                }
            }
        }

        /// <summary>Parse a rule's selector list; <see langword="null"/> (rule dropped) if any item is bad.</summary>
        private List<ISelector>? ParseSelectors(int start, int end)
        {
            if (StripSelectorComments(start, end, out var offsets) is not { } prelude)
            {
                return null;
            }

            var items = CssSelectorLanguage.SplitList(prelude);
            var result = new List<ISelector>(items.Count);
            foreach (var (text, offset) in items)
            {
                if (text.Length == 0)
                {
                    Report(offsets(offset), 0, "Empty selector in a selector list", "the rule was dropped");
                    return null;
                }

                CssSelector selector;
                try
                {
                    selector = _owner._selectors.ParseUnlocated(text);
                }
                catch (SelectorSyntaxException ex)
                {
                    var at = offsets(offset + ex.Position);
                    Report(
                        at,
                        Math.Max(0, offsets(offset + text.Length - 1) + 1 - at),
                        $"{CssExcerpt.ShortenQuoted(ex.Reason)} in selector '{CssExcerpt.Of(text)}'",
                        "the rule was dropped");
                    return null;
                }

                if (selector.UsesTypedPredicates && !CssPredicates.IsEnabled)
                {
                    var at = offsets(offset);
                    Report(
                        at,
                        offsets(offset + text.Length - 1) + 1 - at,
                        $"Selector '{CssExcerpt.Of(text)}' uses an [expr] predicate, which needs CssPredicates.Enable()",
                        "the rule was dropped");
                    return null;
                }

                result.Add(selector);
            }

            return result;
        }

        private List<Declaration> ParseDeclarations(int start, int end)
        {
            var declarations = new List<Declaration>();
            var i = start;

            while (true)
            {
                SkipTrivia(ref i, end);
                while (i < end && _s[i] == ';')
                {
                    i++;
                    SkipTrivia(ref i, end);
                }

                if (i >= end)
                {
                    break;
                }

                var declStart = i;
                if (!IsIdentStart(_s[i]))
                {
                    var badStart = i;
                    i = SkipDeclaration(i, end);
                    Report(badStart, i - badStart, $"Expected a property name, found '{_s[badStart]}'", "the declaration was ignored");
                    continue;
                }

                while (i < end && IsIdentPart(_s[i]))
                {
                    i++;
                }

                var propertyName = _s[declStart..i];
                SkipTrivia(ref i, end);
                if (i >= end || _s[i] != ':')
                {
                    i = SkipDeclaration(i, end);
                    Report(declStart, i - declStart, $"Expected ':' after property '{CssExcerpt.Of(propertyName)}'", "the declaration was ignored");
                    continue;
                }

                i++;
                var valueStart = i;
                var valueEnd = ScanTo(i, stopAtOpenBrace: true, stopAtSemicolon: true, stopAtCloseBrace: false, limit: end);
                if (valueEnd < end && _s[valueEnd] == '{')
                {
                    i = SkipDeclaration(valueEnd, end);
                    if (!IsIgnored(propertyName))
                    {
                        Report(valueEnd, i - valueEnd, "Nested blocks are not supported", "the declaration was ignored");
                    }

                    continue;
                }

                i = Math.Min(valueEnd + 1, end);
                var rawValue = StripValueComments(valueStart, valueEnd).Trim();
                var important = TrimImportant(ref rawValue);

                if (IsIgnored(propertyName))
                {
                    continue;
                }

                if (rawValue.Length == 0)
                {
                    Report(declStart, valueEnd - declStart, $"Property '{CssExcerpt.Of(propertyName)}' has no value", "the declaration was ignored");
                    continue;
                }

                if (!_owner._properties.TryGet(propertyName, out var descriptor)
                    && !_owner._properties.TryGet(propertyName.ToLowerInvariant(), out descriptor))
                {
                    Report(declStart, propertyName.Length, $"Unknown property '{CssExcerpt.Of(propertyName)}'", "the declaration was ignored");
                    continue;
                }

                // A CSS-wide keyword is valid for every property (CSS Cascade 4 §7.3); the cascade
                // resolves it when the value is read. On a shorthand it applies to each longhand.
                if (CascadeKeywordValue.TryParse(rawValue, out var keyword))
                {
                    if (descriptor is IShorthandPropertyDescriptor keywordShorthand)
                    {
                        foreach (var longhand in keywordShorthand.Longhands)
                        {
                            declarations.Add(new Declaration(longhand, keyword, important));
                        }
                    }
                    else
                    {
                        declarations.Add(new Declaration(descriptor.Name, keyword, important));
                    }

                    continue;
                }

                IPropertyValue value;
                IReadOnlyList<KeyValuePair<string, IPropertyValue>>? expanded = null;
                try
                {
                    if (descriptor is IShorthandPropertyDescriptor shorthand)
                    {
                        expanded = shorthand.Expand(rawValue.AsSpan());
                        value = null!;
                    }
                    else
                    {
                        value = descriptor.Parse(rawValue.AsSpan());
                    }
                }
                catch (Exception ex) when (ex is FormatException or ArgumentException or OverflowException)
                {
                    var valueAt = SkipLeadingTrivia(valueStart, valueEnd);
                    var valueStop = valueEnd;
                    while (valueStop > valueAt && char.IsWhiteSpace(_s[valueStop - 1]))
                    {
                        valueStop--;
                    }

                    Report(
                        valueAt,
                        valueStop - valueAt,
                        $"Invalid value for '{CssExcerpt.Of(propertyName)}': {CssExcerpt.ShortenQuoted(ex.Message.TrimEnd('.'))}",
                        "the declaration was ignored");
                    continue;
                }

                if (expanded is not null)
                {
                    // A shorthand is its longhands, declared in place: a later longhand in the
                    // same block overrides one of them, as in CSS.
                    foreach (var (longhand, longhandValue) in expanded)
                    {
                        declarations.Add(new Declaration(longhand, longhandValue, important));
                    }

                    continue;
                }

                declarations.Add(new Declaration(descriptor.Name, value, important));
            }

            return declarations;
        }

        private static bool TrimImportant(ref string value)
        {
            // "!important", "! important", "!IMPORTANT".
            if (!value.EndsWith("important", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var j = value.Length - "important".Length - 1;
            while (j >= 0 && char.IsWhiteSpace(value[j]))
            {
                j--;
            }

            if (j < 0 || value[j] != '!')
            {
                return false;
            }

            value = value[..j].TrimEnd();
            return true;
        }

        /// <summary>Skip an at-rule: up to and including its ';', or its whole {} block.</summary>
        private void SkipAtRule(ref int i)
        {
            var at = i;
            var nameEnd = i + 1;
            while (nameEnd < _s.Length && IsIdentPart(_s[nameEnd]))
            {
                nameEnd++;
            }

            var name = CssExcerpt.Of(_s[at..nameEnd]);
            var stop = ScanTo(nameEnd, stopAtOpenBrace: true, stopAtSemicolon: true, stopAtCloseBrace: false);
            if (stop >= _s.Length)
            {
                i = _s.Length;
                Report(at, i - at, $"At-rule '{name}' is not supported", "it was ignored");
                return;
            }

            if (_s[stop] == ';')
            {
                i = stop + 1;
            }
            else
            {
                var close = MatchingBrace(stop);
                i = close >= _s.Length ? _s.Length : close + 1;
            }

            Report(at, i - at, $"At-rule '{name}' is not supported", "it was ignored");
        }

        /// <summary>Skip a bad declaration: up to and including the next top-level ';' (or a {} block).</summary>
        private int SkipDeclaration(int i, int end)
        {
            var stop = ScanTo(i, stopAtOpenBrace: true, stopAtSemicolon: true, stopAtCloseBrace: false, limit: end);
            if (stop < end && _s[stop] == '{')
            {
                var close = MatchingBrace(stop, end);
                return close >= end ? end : close + 1;
            }

            return Math.Min(stop + 1, end);
        }

        /// <summary>
        /// Scan from <paramref name="i"/> for a stop character outside strings, comments and
        /// blocks. Returns <paramref name="limit"/> (default: the text length) if none. Blocks nest
        /// as in <see cref="MatchingBrace"/>: a closer that does not match the innermost open block
        /// is ignored, so the ']' in <c>(x]; y)</c> does not end the '(' block.
        /// </summary>
        private int ScanTo(int i, bool stopAtOpenBrace, bool stopAtSemicolon, bool stopAtCloseBrace, int limit = -1)
        {
            if (limit < 0)
            {
                limit = _s.Length;
            }

            Stack<char>? closers = null;
            while (i < limit)
            {
                var c = _s[i];
                if (c == '/' && i + 1 < limit && _s[i + 1] == '*')
                {
                    i = CommentEnd(i, limit);
                    continue;
                }

                switch (c)
                {
                    case '"' or '\'':
                        i = StringEnd(i, limit);
                        continue;
                    case '\\':
                        i += 2;
                        continue;
                    case '{' when stopAtOpenBrace && closers is not { Count: > 0 }:
                    case ';' when stopAtSemicolon && closers is not { Count: > 0 }:
                    case '}' when stopAtCloseBrace && closers is not { Count: > 0 }:
                        return i;
                    case '(':
                        (closers ??= new Stack<char>()).Push(')');
                        break;
                    case '[':
                        (closers ??= new Stack<char>()).Push(']');
                        break;
                    case '{':
                        (closers ??= new Stack<char>()).Push('}');
                        break;
                    case ')' or ']' or '}' when closers is { Count: > 0 } && closers.Peek() == c:
                        closers.Pop();
                        break;
                }

                i++;
            }

            return limit;
        }

        /// <summary>
        /// The '}' matching the '{' at <paramref name="open"/>, or the limit if it is never closed.
        /// Blocks nest as CSS Syntax 3 §5.4.8 "consume a simple block" says: a '(' or '[' block
        /// runs to its own closer, so a '}' inside one (<c>x: [}]</c>, <c>url(a}b)</c>) does not
        /// end the rule, and a closer that does not match the innermost open block is ignored.
        /// </summary>
        private int MatchingBrace(int open, int limit = -1)
        {
            if (limit < 0)
            {
                limit = _s.Length;
            }

            var closers = new Stack<char>();
            var i = open;
            while (i < limit)
            {
                var c = _s[i];
                if (c == '/' && i + 1 < limit && _s[i + 1] == '*')
                {
                    i = CommentEnd(i, limit);
                    continue;
                }

                switch (c)
                {
                    case '"' or '\'':
                        i = StringEnd(i, limit);
                        continue;
                    case '\\':
                        i += 2;
                        continue;
                    case '{':
                        closers.Push('}');
                        break;
                    case '(':
                        closers.Push(')');
                        break;
                    case '[':
                        closers.Push(']');
                        break;
                    case '}' or ')' or ']' when closers.Count > 0 && closers.Peek() == c:
                        closers.Pop();
                        if (closers.Count == 0)
                        {
                            return i;
                        }

                        break;
                }

                i++;
            }

            return limit;
        }

        /// <summary>The index just past the string starting at <paramref name="i"/> (or the limit if unterminated).</summary>
        private int StringEnd(int i, int limit)
        {
            var quote = _s[i];
            var open = i;
            i++;
            while (i < limit && _s[i] != quote)
            {
                if (_s[i] == '\\')
                {
                    i++;
                }
                else if (_s[i] == '\n')
                {
                    // CSS: an unescaped newline ends a string as a bad string.
                    Report(open, i - open, "String is not closed before the end of the line", "it was closed there");
                    return i;
                }

                i++;
            }

            if (i >= limit)
            {
                Report(open, limit - open, "String is not closed", "it was closed at the end of the text");
                return limit;
            }

            return i + 1;
        }

        /// <summary>The index just past the comment starting at <paramref name="i"/>.</summary>
        private int CommentEnd(int i, int limit)
        {
            var end = _s.IndexOf("*/", i + 2, StringComparison.Ordinal);
            if (end < 0 || end + 2 > limit)
            {
                if (end < 0)
                {
                    Report(i, _s.Length - i, "Comment is not closed: '*/' is missing", "it runs to the end of the text");
                }

                return limit;
            }

            return end + 2;
        }

        private void SkipTrivia(ref int i, int limit = -1)
        {
            if (limit < 0)
            {
                limit = _s.Length;
            }

            while (i < limit)
            {
                if (char.IsWhiteSpace(_s[i]))
                {
                    i++;
                }
                else if (_s[i] == '/' && i + 1 < limit && _s[i + 1] == '*')
                {
                    i = CommentEnd(i, limit);
                }
                else
                {
                    break;
                }
            }
        }

        private int SkipLeadingTrivia(int i, int limit)
        {
            SkipTrivia(ref i, limit);
            return i;
        }

        /// <summary>
        /// A value's text, [start, end), with each comment replaced by one space (CSS: a comment
        /// separates tokens).
        /// </summary>
        private string StripValueComments(int start, int end)
        {
            if (_s.IndexOf("/*", start, end - start, StringComparison.Ordinal) < 0)
            {
                return _s[start..end];
            }

            var sb = new StringBuilder(end - start);
            var i = start;
            while (i < end)
            {
                var c = _s[i];
                if (c == '/' && i + 1 < end && _s[i + 1] == '*')
                {
                    sb.Append(' ');
                    i = CommentEnd(i, end);
                    continue;
                }

                var next = VerbatimEnd(i, end);
                sb.Append(_s, i, next - i);
                i = next;
            }

            return sb.ToString();
        }

        /// <summary>
        /// A selector list's text, [start, end), without its comments, plus a map from offsets in the
        /// result back to offsets in the source. Whitespace is a combinator in a selector and a
        /// comment is not, so a comment leaves nothing behind: <c>A/**/.b</c> is one compound. Two
        /// names it alone keeps apart (<c>A/**/B</c>, or <c>:not/**/(</c>) are no valid selector:
        /// that is reported, and the result is <see langword="null"/>. Inside <c>[…]</c>, where
        /// whitespace only separates, a comment becomes a space.
        /// </summary>
        private string? StripSelectorComments(int start, int end, out Func<int, int> toSource)
        {
            if (_s.IndexOf("/*", start, end - start, StringComparison.Ordinal) < 0)
            {
                toSource = o => start + o;
                return _s[start..end];
            }

            var sb = new StringBuilder(end - start);
            var map = new List<int>(end - start);
            toSource = o => o < map.Count ? map[o] : end;
            var brackets = 0;
            var inName = false; // the last character kept is part of a name, or the '#' before one
            var i = start;
            while (i < end)
            {
                var c = _s[i];
                if (c == '/' && i + 1 < end && _s[i + 1] == '*')
                {
                    var after = CommentEnd(i, end);
                    var next = after < end ? _s[after] : ' ';
                    if (brackets > 0 || (inName && StartsNumber(after, end)))
                    {
                        // A number is a token of its own: ':nth-child(2n/**/-1)' is '2n -1'.
                        map.Add(i);
                        sb.Append(' ');
                        inName = false;
                    }
                    else if (inName && (IsIdentPart(next) || next is '\\' or '('))
                    {
                        Report(i, after - i, "A comment does not separate two names in a selector; a space does", "the rule was dropped");
                        return null;
                    }

                    i = after;
                    continue;
                }

                brackets += c switch
                {
                    '[' => 1,
                    ']' when brackets > 0 => -1,
                    _ => 0,
                };
                inName = IsIdentPart(c) || c is '#' or '\\';
                for (var stop = VerbatimEnd(i, end); i < stop; i++)
                {
                    map.Add(i);
                    sb.Append(_s[i]);
                }
            }

            return sb.ToString();
        }

        /// <summary>The end of what starts at <paramref name="i"/> and is copied as it is: a string
        /// or an escaped character (neither can hold a comment or a delimiter), or one character.</summary>
        private int VerbatimEnd(int i, int limit) => _s[i] switch
        {
            '"' or '\'' => StringEnd(i, limit),
            '\\' => Math.Min(i + 2, limit),
            _ => i + 1,
        };

        private bool StartsNumber(int i, int limit)
            => i < limit && (char.IsAsciiDigit(_s[i]) || (_s[i] == '-' && i + 1 < limit && char.IsAsciiDigit(_s[i + 1])));

        private bool IsIgnored(string propertyName) => _owner._ignored?.Contains(propertyName) == true;

        private void Report(int offset, int length, string message, string recovery)
        {
            // The same bad string or comment is seen by more than one scan; report it once.
            if (!_reported.Add((offset, message)))
            {
                return;
            }

            offset = Math.Clamp(offset, 0, _s.Length);
            length = Math.Clamp(length, 0, _s.Length - offset);
            _lines ??= new LineMap(_s);
            var (line, column) = _lines.Locate(offset);
            if (_owner._options.Strict)
            {
                // Nothing was recovered from: the parse stops here.
                throw new CssParseException(
                    new CssDiagnostic(_name, line, column, offset, length, CssDiagnosticSeverity.Error, message, Recovery: null));
            }

            if (_diagnostics.Count >= MaxDiagnostics)
            {
                // A hostile sheet (a megabyte of ';') would otherwise cost a diagnostic per
                // character. Parsing goes on; only the reporting stops.
                if (_diagnostics.Count == MaxDiagnostics)
                {
                    _diagnostics.Add(new CssDiagnostic(
                        _name, line, column, offset, length, CssDiagnosticSeverity.Error,
                        $"More than {MaxDiagnostics} problems", "the rest of this source's problems were not reported"));
                }

                return;
            }

            _diagnostics.Add(new CssDiagnostic(_name, line, column, offset, length, CssDiagnosticSeverity.Error, message, recovery));
        }

        private static bool IsIdentStart(char c) => char.IsLetter(c) || c == '_' || c == '-';

        private static bool IsIdentPart(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '-';
    }
}
