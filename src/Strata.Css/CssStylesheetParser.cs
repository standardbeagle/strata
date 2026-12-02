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
/// spoils and is reported as a <see cref="CssDiagnostic"/> with its line and column:</para>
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
/// <para>Comments are allowed anywhere whitespace is, including inside values. Property names
/// are ASCII case-insensitive (looked up exactly first, then lower-cased). Values are passed,
/// comment-free and trimmed, to the <see cref="IPropertyDescriptor.Parse"/> of the
/// descriptor registered in the <see cref="IPropertyRegistry"/>. Within one rule a later
/// declaration of the same property overrides an earlier one, as in CSS.</para>
/// <para>With <see cref="CssParseOptions.Strict"/> the first problem throws a
/// <see cref="CssParseException"/> instead.</para>
/// </remarks>
public sealed class CssStylesheetParser
{
    private readonly CssSelectorLanguage _selectors;
    private readonly IPropertyRegistry _properties;
    private readonly CssParseOptions _options;

    /// <summary>Create a stylesheet parser using a CSS selector language and a property registry.</summary>
    public CssStylesheetParser(CssSelectorLanguage selectors, IPropertyRegistry properties)
        : this(selectors, properties, null)
    {
    }

    /// <summary>Create a stylesheet parser with explicit <paramref name="options"/>.</summary>
    public CssStylesheetParser(CssSelectorLanguage selectors, IPropertyRegistry properties, CssParseOptions? options)
    {
        ArgumentNullException.ThrowIfNull(selectors);
        ArgumentNullException.ThrowIfNull(properties);
        _selectors = selectors;
        _properties = properties;
        _options = options ?? CssParseOptions.Default;
    }

    /// <summary>
    /// Parse a stylesheet source string, recovering from errors (diagnostics are discarded; use
    /// the <see cref="Parse(string, out IReadOnlyList{CssDiagnostic})"/> overload to see them).
    /// </summary>
    /// <exception cref="CssParseException">Only in <see cref="CssParseOptions.Strict"/> mode.</exception>
    public IStylesheet Parse(string source) => Parse(source, out _);

    /// <summary>Parse a stylesheet source string and report every problem found.</summary>
    /// <param name="source">The CSS text.</param>
    /// <param name="diagnostics">Each recovered-from problem, in source order. Empty for a clean sheet.</param>
    /// <exception cref="CssParseException">Only in <see cref="CssParseOptions.Strict"/> mode.</exception>
    public IStylesheet Parse(string source, out IReadOnlyList<CssDiagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(source);
        var run = new Run(this, source);
        var rules = run.ParseSheet();
        diagnostics = run.Diagnostics;

        // Version is a hash-equivalent integer of the rule count + content order. Real
        // hot-reload callers re-construct the stylesheet from a newer source; the cascade
        // engine reads Version, not content.
        return new Stylesheet(rules, version: rules.Count);
    }

    /// <summary>One parse of one source text.</summary>
    private sealed class Run
    {
        private readonly CssStylesheetParser _owner;
        private readonly string _s;
        private readonly List<CssDiagnostic> _diagnostics = new();
        private readonly HashSet<(int, string)> _reported = new();
        private LineMap? _lines;

        public Run(CssStylesheetParser owner, string source)
        {
            _owner = owner;
            _s = source;
        }

        public IReadOnlyList<CssDiagnostic> Diagnostics => _diagnostics;

        public List<IRule> ParseSheet()
        {
            var rules = new List<IRule>();
            var order = 0;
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
                        Report(i, "Unexpected '}' ignored");
                        i++;
                        continue;
                    case ';':
                        Report(i, "Unexpected ';' ignored");
                        i++;
                        continue;
                }

                var preludeStart = i;
                var open = ScanTo(i, stopAtOpenBrace: true, stopAtSemicolon: false, stopAtCloseBrace: true);
                if (open >= _s.Length)
                {
                    Report(preludeStart, "Expected '{' after the selector; the text was ignored");
                    break;
                }

                if (_s[open] == '}')
                {
                    Report(preludeStart, "Expected '{' after the selector; the text up to '}' was ignored");
                    i = open + 1;
                    continue;
                }

                var close = MatchingBrace(open);
                int bodyEnd;
                if (close >= _s.Length)
                {
                    Report(open, "Rule is not closed: a '}' is missing (closed at the end of the text)");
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

            return rules;
        }

        /// <summary>Parse a rule's selector list; <see langword="null"/> (rule dropped) if any item is bad.</summary>
        private List<ISelector>? ParseSelectors(int start, int end)
        {
            var prelude = StripComments(start, end, out var offsets);
            var items = CssSelectorLanguage.SplitList(prelude);
            var result = new List<ISelector>(items.Count);
            foreach (var (text, offset) in items)
            {
                if (text.Length == 0)
                {
                    Report(offsets(offset), "Empty selector in a selector list; the rule was dropped");
                    return null;
                }

                CssSelector selector;
                try
                {
                    selector = _owner._selectors.ParseUnlocated(text);
                }
                catch (SelectorSyntaxException ex)
                {
                    Report(offsets(offset + ex.Position), $"{ex.Reason} in selector '{text}'; the rule was dropped");
                    return null;
                }

                if (selector.UsesTypedPredicates && !CssPredicates.IsEnabled)
                {
                    Report(
                        offsets(offset),
                        $"Selector '{text}' uses an [expr] predicate, which needs CssPredicates.Enable(); the rule was dropped");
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
                    Report(i, $"Expected a property name, found '{_s[i]}'; the declaration was ignored");
                    i = SkipDeclaration(i, end);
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
                    Report(declStart, $"Expected ':' after property '{propertyName}'; the declaration was ignored");
                    i = SkipDeclaration(i, end);
                    continue;
                }

                i++;
                var valueStart = i;
                var valueEnd = ScanTo(i, stopAtOpenBrace: true, stopAtSemicolon: true, stopAtCloseBrace: false, limit: end);
                if (valueEnd < end && _s[valueEnd] == '{')
                {
                    Report(valueEnd, "Nested blocks are not supported; the declaration was ignored");
                    i = SkipDeclaration(valueEnd, end);
                    continue;
                }

                i = Math.Min(valueEnd + 1, end);
                var rawValue = StripComments(valueStart, valueEnd, out _).Trim();
                var important = TrimImportant(ref rawValue);

                if (rawValue.Length == 0)
                {
                    Report(declStart, $"Property '{propertyName}' has no value; the declaration was ignored");
                    continue;
                }

                if (!_owner._properties.TryGet(propertyName, out var descriptor)
                    && !_owner._properties.TryGet(propertyName.ToLowerInvariant(), out descriptor))
                {
                    Report(declStart, $"Unknown property '{propertyName}'; the declaration was ignored");
                    continue;
                }

                IPropertyValue value;
                try
                {
                    value = descriptor.Parse(rawValue.AsSpan());
                }
                catch (Exception ex) when (ex is FormatException or ArgumentException or OverflowException)
                {
                    Report(
                        SkipLeadingTrivia(valueStart, valueEnd),
                        $"Invalid value for '{propertyName}': {ex.Message.TrimEnd('.')}; the declaration was ignored");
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

            var name = _s[at..nameEnd];
            var stop = ScanTo(nameEnd, stopAtOpenBrace: true, stopAtSemicolon: true, stopAtCloseBrace: false);
            if (stop >= _s.Length)
            {
                Report(at, $"At-rule '{name}' is not supported; it was ignored");
                i = _s.Length;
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

            Report(at, $"At-rule '{name}' is not supported; it was ignored");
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
        /// parentheses/brackets. Returns <paramref name="limit"/> (default: the text length) if none.
        /// </summary>
        private int ScanTo(int i, bool stopAtOpenBrace, bool stopAtSemicolon, bool stopAtCloseBrace, int limit = -1)
        {
            if (limit < 0)
            {
                limit = _s.Length;
            }

            var depth = 0;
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
                    case '(' or '[':
                        depth++;
                        break;
                    case ')' or ']':
                        if (depth > 0)
                        {
                            depth--;
                        }

                        break;
                    case '{' when stopAtOpenBrace && depth == 0:
                    case ';' when stopAtSemicolon && depth == 0:
                    case '}' when stopAtCloseBrace && depth == 0:
                        return i;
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
                    Report(open, "String is not closed before the end of the line");
                    return i;
                }

                i++;
            }

            if (i >= limit)
            {
                Report(open, "String is not closed");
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
                    Report(i, "Comment is not closed: '*/' is missing");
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
        /// The text in [start, end) with each comment replaced by one space (CSS: a comment
        /// separates tokens), plus a map from offsets in the result back to offsets in the source.
        /// </summary>
        private string StripComments(int start, int end, out Func<int, int> toSource)
        {
            if (_s.IndexOf("/*", start, end - start, StringComparison.Ordinal) < 0)
            {
                toSource = o => start + o;
                return _s[start..end];
            }

            var sb = new StringBuilder(end - start);
            var map = new List<int>(end - start);
            var i = start;
            while (i < end)
            {
                var c = _s[i];
                if (c == '/' && i + 1 < end && _s[i + 1] == '*')
                {
                    map.Add(i);
                    sb.Append(' ');
                    i = CommentEnd(i, end);
                    continue;
                }

                if (c is '"' or '\'')
                {
                    var stringEnd = StringEnd(i, end);
                    for (; i < stringEnd; i++)
                    {
                        map.Add(i);
                        sb.Append(_s[i]);
                    }

                    continue;
                }

                map.Add(i);
                sb.Append(c);
                i++;
            }

            var captured = map;
            toSource = o => o < captured.Count ? captured[o] : end;
            return sb.ToString();
        }

        private void Report(int offset, string message)
        {
            // The same bad string or comment is seen by more than one scan; report it once.
            if (!_reported.Add((offset, message)))
            {
                return;
            }

            _lines ??= new LineMap(_s);
            var (line, column) = _lines.Locate(Math.Min(offset, _s.Length));
            if (_owner._options.Strict)
            {
                throw new CssParseException(message, offset, line, column);
            }

            _diagnostics.Add(new CssDiagnostic(line, column, message));
        }

        private static bool IsIdentStart(char c) => char.IsLetter(c) || c == '_' || c == '-';

        private static bool IsIdentPart(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '-';
    }
}
