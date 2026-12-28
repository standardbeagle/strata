namespace Strata.Css;

/// <summary>
/// Hand-written parser for the Strata CSS selector subset.
/// </summary>
/// <remarks>
/// Supports: type, universal, id, class, attribute (7 ops), combinators (descendant /
/// child / adj-sibling / gen-sibling), simple pseudo-classes (<c>:name</c>), and the
/// functional pseudo-classes <c>:not</c>, <c>:is</c>, <c>:where</c>, <c>:has</c>,
/// <c>:nth-child(an+b)</c>, <c>:nth-last-child</c>, <c>:nth-of-type</c>, <c>:nth-last-of-type</c>.
/// <para>Pseudo-elements (<c>::</c>) are an explicit failure. Every error is a
/// <see cref="SelectorSyntaxException"/> carrying the offset into the source.</para>
/// </remarks>
internal static class SelectorParser
{
    /// <summary>
    /// How deeply functional pseudo-classes (<c>:not</c>, <c>:is</c>, <c>:where</c>,
    /// <c>:has</c>) may nest. The parser and the matcher recurse once per level, so without a
    /// bound a hostile selector such as <c>:is(:is(:is(…</c> overflows the stack, which no
    /// caller can catch. Real selectors nest two or three levels.
    /// </summary>
    internal const int MaxNesting = 32;

    /// <summary>Parse one complex selector. Errors are <see cref="SelectorSyntaxException"/>s carrying the offset.</summary>
    public static ComplexSelector Parse(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var src = source.AsSpan();
        var i = 0;
        var result = ParseComplex(src, ref i, 0);
        SkipWhitespace(src, ref i);
        if (i < src.Length)
        {
            throw Error($"Unexpected '{src[i]}'", i);
        }

        return result;
    }

    /// <summary>
    /// Parse a comma-separated selector list in place, stopping before an unbalanced ')' (the end
    /// of a functional pseudo-class) or the end of input.
    /// </summary>
    private static ComplexSelector[] ParseListInPlace(ReadOnlySpan<char> src, ref int i, int depth)
    {
        var list = new List<ComplexSelector>();
        while (true)
        {
            SkipWhitespace(src, ref i);
            list.Add(ParseComplex(src, ref i, depth));
            SkipWhitespace(src, ref i);
            if (i < src.Length && src[i] == ',')
            {
                i++;
                continue;
            }

            return list.ToArray();
        }
    }

    internal static SelectorSyntaxException Error(string reason, int position) => new(reason, position);

    private static ComplexSelector ParseComplex(ReadOnlySpan<char> src, ref int i, int depth)
    {
        var parts = new List<CompoundSelector>();
        var combinators = new List<Combinator>();

        SkipWhitespace(src, ref i);
        if (i >= src.Length || IsStopChar(src[i]))
        {
            throw Error("Empty selector", i);
        }

        parts.Add(ParseCompound(src, ref i, depth));

        while (i < src.Length && !IsStopChar(src[i]))
        {
            var hadWs = HasWhitespace(src, i);
            SkipWhitespace(src, ref i);
            if (i >= src.Length || IsStopChar(src[i]))
            {
                break;
            }

            Combinator combinator;
            switch (src[i])
            {
                case '>':
                    combinator = Combinator.Child;
                    i++;
                    SkipWhitespace(src, ref i);
                    break;
                case '+':
                    combinator = Combinator.AdjacentSibling;
                    i++;
                    SkipWhitespace(src, ref i);
                    break;
                case '~':
                    combinator = Combinator.GeneralSibling;
                    i++;
                    SkipWhitespace(src, ref i);
                    break;
                default:
                    if (!hadWs)
                    {
                        throw Error($"Unexpected '{src[i]}'", i);
                    }

                    combinator = Combinator.Descendant;
                    break;
            }

            combinators.Add(combinator);
            parts.Add(ParseCompound(src, ref i, depth));
        }

        parts.Reverse();
        combinators.Reverse();

        return new ComplexSelector
        {
            Parts = parts.ToArray(),
            Combinators = combinators.ToArray(),
            Specificity = ComputeSpecificity(parts),
        };
    }

    private static CompoundSelector ParseCompound(ReadOnlySpan<char> src, ref int i, int depth)
    {
        string? kind = null;
        var isUniversal = false;
        string? id = null;
        var classes = new List<string>();
        var attributes = new List<AttributeMatcher>();
        var typedPredicates = new List<TypedPredicate>();
        var pseudos = new List<PseudoEntry>();
        var any = false;

        while (i < src.Length)
        {
            var c = src[i];
            if (c == '*')
            {
                if (any)
                {
                    throw Error("Universal '*' must lead a compound selector", i);
                }

                isUniversal = true;
                i++;
                any = true;
            }
            else if (IsIdentStart(c) || StartsEscape(src, i))
            {
                if (kind is not null || isUniversal)
                {
                    break;
                }

                if (any)
                {
                    break;
                }

                kind = ReadIdent(src, ref i);
                any = true;
            }
            else if (c == '#')
            {
                if (id is not null)
                {
                    throw Error("Duplicate '#id'", i);
                }

                i++;
                id = ReadName(src, ref i);
                any = true;
            }
            else if (c == '.')
            {
                i++;
                classes.Add(ReadIdent(src, ref i));
                any = true;
            }
            else if (c == '[')
            {
                i++;
                ParseBracketed(src, ref i, attributes, typedPredicates);
                any = true;
            }
            else if (c == ':')
            {
                var colon = i;
                i++;
                if (i < src.Length && src[i] == ':')
                {
                    throw Error("Pseudo-elements (::name) are not supported", colon);
                }

                pseudos.Add(ParsePseudo(src, ref i, colon, depth));
                any = true;
            }
            else
            {
                break;
            }
        }

        if (!any)
        {
            throw Error("Expected a simple selector", i);
        }

        return new CompoundSelector
        {
            Kind = kind,
            IsUniversal = isUniversal && kind is null,
            Id = id,
            Classes = classes.ToArray(),
            Attributes = attributes.ToArray(),
            TypedPredicates = typedPredicates.ToArray(),
            Pseudos = pseudos.ToArray(),
        };
    }

    /// <summary>
    /// Read the content of <c>[...]</c> and dispatch to either <see cref="AttributeMatcher"/>
    /// (simple <c>attr (op value)?</c>) or <see cref="TypedPredicate"/> (expression).
    /// Heuristic: if the content matches <c>IDENT (op (STRING|IDENT))?</c> exactly, it's
    /// simple. Otherwise it's an expression. This matches spec §3.1's distinction.
    /// </summary>
    private static void ParseBracketed(
        ReadOnlySpan<char> src,
        ref int i,
        List<AttributeMatcher> attributes,
        List<TypedPredicate> typedPredicates)
    {
        // Scan to matching ']' with quote + paren awareness; capture content.
        var open = i - 1;
        var start = i;
        var depth = 0;
        while (i < src.Length)
        {
            var c = src[i];
            if (c == '"' || c == '\'')
            {
                i++;
                while (i < src.Length && src[i] != c)
                {
                    if (src[i] == '\\' && i + 1 < src.Length)
                    {
                        i++;
                    }

                    i++;
                }

                if (i < src.Length)
                {
                    i++;
                }

                continue;
            }

            if (c == '\\' && i + 1 < src.Length)
            {
                i += 2;
                continue;
            }

            if (c == '(' || c == '[')
            {
                depth++;
            }
            else if (c == ')')
            {
                depth--;
            }
            else if (c == ']')
            {
                if (depth == 0)
                {
                    break;
                }

                depth--;
            }

            i++;
        }

        if (i >= src.Length || src[i] != ']')
        {
            throw Error("Unclosed '['", open);
        }

        var content = src[start..i].ToString();
        i++; // consume ']'

        if (TryParseSimpleAttribute(content, out var attr, out var modifierError))
        {
            attributes.Add(attr);
        }
        else if (modifierError is not null)
        {
            throw Error(modifierError, open);
        }
        else
        {
            try
            {
                typedPredicates.Add(new TypedPredicate(content.Trim()) { Position = open });
            }
            catch (FormatException ex)
            {
                throw Error($"Invalid predicate [{content.Trim()}]: {ex.Message.TrimEnd('.')}", open);
            }
        }
    }

    private static TypedPredicate? TryTypedPredicate(string expression)
    {
        try
        {
            return new TypedPredicate(expression);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// Try parsing <paramref name="content"/> as the simple attribute form
    /// <c>IDENT (op (STRING|IDENT))?</c>. Returns false if the content uses any other
    /// operator or extra tokens — caller treats those as a typed predicate.
    /// </summary>
    private static bool TryParseSimpleAttribute(string content, out AttributeMatcher attr, out string? modifierError)
    {
        attr = null!;
        modifierError = null;
        var src = content.AsSpan();
        var i = 0;
        SkipWhitespace(src, ref i);
        if (i >= src.Length || !(IsIdentStart(src[i]) || StartsEscape(src, i)))
        {
            return false;
        }

        var name = ReadIdent(src, ref i);
        SkipWhitespace(src, ref i);

        if (i >= src.Length)
        {
            attr = new AttributeMatcher { Name = name, Op = AttrOp.Exists };
            return true;
        }

        // Numeric comparison: IDENT ('>' | '>=' | '<' | '<=') NUMBER. Read through the node's
        // attribute (no reflection), so it works without CssPredicates.Enable().
        if (src[i] is '>' or '<')
        {
            var greater = src[i] == '>';
            i++;
            var orEqual = i < src.Length && src[i] == '=';
            if (orEqual)
            {
                i++;
            }

            SkipWhitespace(src, ref i);
            if (!TryReadNumber(src, ref i, out var number))
            {
                return false;
            }

            SkipWhitespace(src, ref i);
            if (i < src.Length)
            {
                return false; // e.g. "CPU > 50 and ..." → typed predicate
            }

            attr = new AttributeMatcher
            {
                Name = name,
                Op = (greater, orEqual) switch
                {
                    (true, false) => AttrOp.GreaterThan,
                    (true, true) => AttrOp.GreaterOrEqual,
                    (false, false) => AttrOp.LessThan,
                    _ => AttrOp.LessOrEqual,
                },
                Number = number,
                Fallback = TryTypedPredicate(content.Trim()),
            };
            return true;
        }

        // Otherwise the operator must be exactly one of the simple forms: = ^= $= *= ~= |=.
        AttrOp op;
        if (i + 1 < src.Length && src[i + 1] == '=' && src[i] != '=')
        {
            op = src[i] switch
            {
                '^' => AttrOp.StartsWith,
                '$' => AttrOp.EndsWith,
                '*' => AttrOp.Contains,
                '~' => AttrOp.Includes,
                '|' => AttrOp.DashMatch,
                _ => AttrOp.Exists,
            };
            if (op == AttrOp.Exists)
            {
                return false;
            }

            i += 2;
        }
        else if (src[i] == '=' && (i + 1 >= src.Length || src[i + 1] != '='))
        {
            op = AttrOp.Equals;
            i++;
        }
        else
        {
            return false; // not simple — typed predicate
        }

        SkipWhitespace(src, ref i);
        if (i >= src.Length)
        {
            return false;
        }

        string value;
        ExactNumber? numeric = null;
        if (src[i] == '"' || src[i] == '\'')
        {
            try
            {
                value = ReadString(src, ref i);
            }
            catch (FormatException)
            {
                return false;
            }
        }
        else if ((IsIdentStart(src[i]) && !(src[i] == '-' && i + 1 < src.Length && char.IsAsciiDigit(src[i + 1])))
            || StartsEscape(src, i))
        {
            value = ReadIdent(src, ref i);
        }
        else if (op == AttrOp.Equals)
        {
            // [Id=5]: CSS wants an identifier or string, but a bare number is unambiguous.
            var numberStart = i;
            if (!TryReadNumber(src, ref i, out var n))
            {
                return false;
            }

            value = src[numberStart..i].ToString();
            numeric = n;
        }
        else
        {
            return false;
        }

        SkipWhitespace(src, ref i);

        // Selectors 4 §6.3: a trailing 'i' compares the value ASCII case-insensitively, 's'
        // case-sensitively (the default here). The flag itself is ASCII case-insensitive.
        var ignoreCase = false;
        if (i < src.Length && (IsIdentStart(src[i]) || StartsEscape(src, i)))
        {
            var flagStart = i;
            var flag = ReadIdent(src, ref i);
            SkipWhitespace(src, ref i);
            if (i < src.Length)
            {
                return false; // more tokens → typed predicate
            }

            if (flag is "i" or "I")
            {
                ignoreCase = true;
            }
            else if (flag is not ("s" or "S"))
            {
                modifierError = $"Unknown attribute selector modifier '{flag}' at offset {flagStart} of [{content.Trim()}]; expected 'i' (ignore case) or 's'";
                return false;
            }
        }

        if (i < src.Length)
        {
            return false; // trailing tokens → typed predicate
        }

        attr = new AttributeMatcher
        {
            Name = name,
            Op = op,
            Value = ignoreCase ? AsciiLower(value) : value,
            Number = numeric,
            IgnoreCase = ignoreCase,
        };
        return true;
    }

    /// <summary><paramref name="s"/> with A–Z lowered and every other character kept (CSS's
    /// ASCII case-insensitivity).</summary>
    internal static string AsciiLower(string s)
    {
        if (!s.AsSpan().ContainsAnyInRange('A', 'Z'))
        {
            return s;
        }

        return string.Create(s.Length, s, static (span, source) =>
        {
            for (var k = 0; k < source.Length; k++)
            {
                var c = source[k];
                span[k] = char.IsAsciiLetterUpper(c) ? (char)(c + ('a' - 'A')) : c;
            }
        });
    }

    private static bool TryReadNumber(ReadOnlySpan<char> src, ref int i, out ExactNumber value)
    {
        var start = i;
        var j = i;
        if (j < src.Length && src[j] is '+' or '-')
        {
            j++;
        }

        var digits = 0;
        while (j < src.Length && char.IsAsciiDigit(src[j]))
        {
            j++;
            digits++;
        }

        if (j < src.Length && src[j] == '.')
        {
            j++;
            while (j < src.Length && char.IsAsciiDigit(src[j]))
            {
                j++;
                digits++;
            }
        }

        if (digits == 0 || !ExactNumber.TryParse(src[start..j], out value))
        {
            value = default;
            return false;
        }

        i = j;
        return true;
    }

    private static PseudoEntry ParsePseudo(ReadOnlySpan<char> src, ref int i, int colon, int depth)
    {
        var name = ReadIdent(src, ref i);

        if (i >= src.Length || src[i] != '(')
        {
            return new SimplePseudo(name, colon);
        }

        var open = i;
        i++; // consume '('
        if (name is "not" or "is" or "where" or "has" && depth + 1 > MaxNesting)
        {
            throw Error($"Functional pseudo-classes nest more than {MaxNesting} deep", colon);
        }

        PseudoEntry entry;
        switch (name)
        {
            case "not":
                entry = new NotPseudo(ParseListInPlace(src, ref i, depth + 1));
                break;
            case "is":
                entry = new IsPseudo(ParseListInPlace(src, ref i, depth + 1));
                break;
            case "where":
                entry = new WherePseudo(ParseListInPlace(src, ref i, depth + 1));
                break;
            case "has":
                entry = new HasPseudo(ParseRelativeList(src, ref i, depth + 1));
                break;
            case "nth-child" or "nth-last-child" or "nth-of-type" or "nth-last-of-type":
                var argStart = i;
                while (i < src.Length && src[i] != ')')
                {
                    i++;
                }

                try
                {
                    var (a, b) = ParseNth(name, src[argStart..i].ToString());
                    entry = new NthPseudo(a, b, fromEnd: name.Contains("-last-", StringComparison.Ordinal), ofType: name.EndsWith("-of-type", StringComparison.Ordinal));
                }
                catch (FormatException ex)
                {
                    throw Error(ex.Message.TrimEnd('.'), argStart);
                }

                break;
            default:
                throw Error($"Unknown functional pseudo-class ':{name}()'", colon);
        }

        if (i >= src.Length || src[i] != ')')
        {
            throw Error($"Expected ')' to close ':{name}('", i >= src.Length ? open : i);
        }

        i++; // consume ')'
        return entry;
    }

    /// <summary>
    /// A <c>&lt;relative-selector-list&gt;</c> (the argument of <c>:has()</c>): each item may
    /// start with a combinator (<c>&gt;</c>, <c>+</c>, <c>~</c>; descendant when none is
    /// written) and is anchored at the element <c>:has()</c> is tested against.
    /// </summary>
    private static ComplexSelector[] ParseRelativeList(ReadOnlySpan<char> src, ref int i, int depth)
    {
        var list = new List<ComplexSelector>();
        while (true)
        {
            SkipWhitespace(src, ref i);
            var leading = Combinator.Descendant;
            if (i < src.Length && src[i] is '>' or '+' or '~')
            {
                leading = src[i] switch
                {
                    '>' => Combinator.Child,
                    '+' => Combinator.AdjacentSibling,
                    _ => Combinator.GeneralSibling,
                };
                i++;
                SkipWhitespace(src, ref i);
            }

            var complex = ParseComplex(src, ref i, depth);
            list.Add(new ComplexSelector
            {
                Parts = [.. complex.Parts, CompoundSelector.Anchor],
                Combinators = [.. complex.Combinators, leading],
                Specificity = complex.Specificity,
            });
            SkipWhitespace(src, ref i);
            if (i < src.Length && src[i] == ',')
            {
                i++;
                continue;
            }

            return list.ToArray();
        }
    }

    /// <summary>The <c>An+B</c> argument (CSS Syntax 3 §6) of <c>:<paramref name="name"/>()</c>.</summary>
    private static (int A, int B) ParseNth(string name, string args)
    {
        var s = args.Trim();
        switch (s.ToLowerInvariant())
        {
            case "odd":
                return (2, 1);
            case "even":
                return (2, 0);
        }

        // Forms: 'n', '-n', 'an', 'an+b', 'an-b', 'b'.
        int a, b = 0;
        var lower = s.ToLowerInvariant();
        var nPos = lower.IndexOf('n');

        if (nPos < 0)
        {
            // pure constant
            if (!int.TryParse(s, System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out b))
            {
                throw new FormatException($":{name}() argument '{s}' is not valid.");
            }

            return (0, b);
        }

        // coefficient before 'n'
        var coeff = lower[..nPos];
        a = coeff switch
        {
            "" or "+" => 1,
            "-" => -1,
            _ => int.TryParse(coeff, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : throw new FormatException($":{name}() argument '{s}' is not valid."),
        };

        // The offset is signed: 'n+2', 'n + 2' and 'n +2', but not 'n2' (an identifier), 'n 2' or 'n+'.
        var rest = s[(nPos + 1)..].TrimStart();
        if (rest.Length > 0)
        {
            var sign = rest[0] switch { '+' => 1, '-' => -1, _ => 0 };
            if (sign == 0
                || !int.TryParse(rest[1..].TrimStart(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var offset))
            {
                throw new FormatException($":{name}() argument '{s}' is not valid.");
            }

            b = sign * offset;
        }

        return (a, b);
    }

    private static Specificity ComputeSpecificity(List<CompoundSelector> parts)
    {
        var spec = Strata.Specificity.Zero;
        foreach (var p in parts)
        {
            if (p.Id is not null)
            {
                spec += new Specificity(1, 0, 0);
            }

            // Typed predicates count like attribute selectors per spec §3.1 (B component).
            spec += new Specificity(0, p.Classes.Length + p.Attributes.Length + p.TypedPredicates.Length, 0);

            if (p.Kind is not null)
            {
                spec += new Specificity(0, 0, 1);
            }

            foreach (var pseudo in p.Pseudos)
            {
                spec += pseudo.Specificity;
            }
        }

        return spec;
    }

    private static bool IsIdentStart(char c) => char.IsLetter(c) || c == '_' || c == '-';

    private static bool IsIdentPart(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '-';

    private static bool IsStopChar(char c) => c == ',' || c == ')';

    private static bool HasWhitespace(ReadOnlySpan<char> src, int i)
        => i < src.Length && (src[i] == ' ' || src[i] == '\t' || src[i] == '\n' || src[i] == '\r');

    /// <summary>A backslash that begins a CSS escape (CSS Syntax 3 §4.3.8: not before a newline).</summary>
    private static bool StartsEscape(ReadOnlySpan<char> src, int i)
        => i + 1 < src.Length && src[i] == '\\' && src[i + 1] is not ('\n' or '\r' or '\f');

    /// <summary>
    /// An identifier, with CSS escapes decoded: <c>first\ name</c> is <c>first name</c>,
    /// <c>a\.b</c> is <c>a.b</c>, <c>\31 23</c> is <c>123</c>. Escapes are how a selector names
    /// an attribute, class or kind that is not a plain identifier (a JSON key with a space or a dot).
    /// </summary>
    private static string ReadIdent(ReadOnlySpan<char> src, ref int i)
    {
        if (i >= src.Length || !(IsIdentStart(src[i]) || StartsEscape(src, i)))
        {
            throw Error("Expected an identifier", i);
        }

        return ReadNameChars(src, ref i);
    }

    /// <summary>
    /// The name after <c>#</c>: identifier characters, which (as in a CSS hash token) may start
    /// with a digit, so a numeric id such as a process id is <c>#1234</c>.
    /// </summary>
    private static string ReadName(ReadOnlySpan<char> src, ref int i)
    {
        if (i >= src.Length || !(IsIdentPart(src[i]) || StartsEscape(src, i)))
        {
            throw Error("Expected an identifier", i);
        }

        return ReadNameChars(src, ref i);
    }

    private static string ReadNameChars(ReadOnlySpan<char> src, ref int i)
    {
        var start = i;
        while (i < src.Length && IsIdentPart(src[i]))
        {
            i++;
        }

        if (!StartsEscape(src, i))
        {
            return src[start..i].ToString();
        }

        var sb = new System.Text.StringBuilder();
        sb.Append(src[start..i]);
        while (i < src.Length)
        {
            if (StartsEscape(src, i))
            {
                i++;
                ReadEscape(src, ref i, sb);
            }
            else if (IsIdentPart(src[i]))
            {
                sb.Append(src[i]);
                i++;
            }
            else
            {
                break;
            }
        }

        return sb.ToString();
    }

    private static string ReadString(ReadOnlySpan<char> src, ref int i)
    {
        var quote = src[i];
        var open = i;
        i++;
        var sb = new System.Text.StringBuilder();
        while (i < src.Length && src[i] != quote)
        {
            if (src[i] == '\\')
            {
                i++;
                ReadEscape(src, ref i, sb);
                continue;
            }

            sb.Append(src[i]);
            i++;
        }

        if (i >= src.Length)
        {
            throw Error("Unterminated string", open);
        }

        i++;
        return sb.ToString();
    }

    /// <summary>
    /// CSS Syntax 3 §4.3.7 "consume an escaped code point", entered just after the backslash:
    /// 1–6 hex digits (plus one optional whitespace) name a code point; a newline is a line
    /// continuation; anything else stands for itself.
    /// </summary>
    internal static void ReadEscape(ReadOnlySpan<char> src, ref int i, System.Text.StringBuilder sb)
    {
        if (i >= src.Length)
        {
            sb.Append('\uFFFD');
            return;
        }

        if (char.IsAsciiHexDigit(src[i]))
        {
            var start = i;
            while (i < src.Length && i - start < 6 && char.IsAsciiHexDigit(src[i]))
            {
                i++;
            }

            var cp = int.Parse(src[start..i], System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture);
            if (i < src.Length && src[i] is ' ' or '\t' or '\n')
            {
                i++;
            }
            else if (i + 1 < src.Length && src[i] == '\r' && src[i + 1] == '\n')
            {
                i += 2;
            }
            else if (i < src.Length && src[i] == '\r')
            {
                i++;
            }

            if (cp == 0 || cp > 0x10FFFF || cp is >= 0xD800 and <= 0xDFFF)
            {
                sb.Append('\uFFFD');
            }
            else
            {
                sb.Append(char.ConvertFromUtf32(cp));
            }

            return;
        }

        if (src[i] == '\n')
        {
            i++;
            return;
        }

        sb.Append(src[i]);
        i++;
    }

    private static void SkipWhitespace(ReadOnlySpan<char> src, ref int i)
    {
        while (i < src.Length && (src[i] == ' ' || src[i] == '\t' || src[i] == '\n' || src[i] == '\r'))
        {
            i++;
        }
    }
}

/// <summary>A selector syntax error at a known offset into the selector source.</summary>
internal sealed class SelectorSyntaxException : FormatException
{
    public SelectorSyntaxException(string reason, int position)
        : base($"{reason} at position {position}.")
    {
        Reason = reason;
        Position = position;
    }

    /// <summary>The message without its location.</summary>
    public string Reason { get; }

    /// <summary>Zero-based offset into the selector source.</summary>
    public int Position { get; }
}
