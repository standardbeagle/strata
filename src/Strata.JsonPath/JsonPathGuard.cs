using System.Collections.Concurrent;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Json.Path;

namespace Strata.JsonPath;

/// <summary>
/// Parses and evaluates JSONPath (JsonPath.Net) so that no path and no document can crash the
/// process or run without bound: the limits below, checked before JsonPath.Net sees the text, and
/// <c>match()</c>/<c>search()</c> on a regular-expression engine that runs in linear time.
/// </summary>
/// <remarks>
/// JsonPath.Net's parser and evaluator recurse (per bracket, per operator, per segment, per
/// document level), its parser re-parses a nested filter once per alternative it tries (time
/// doubles per level), and a segment with several selectors multiplies the result. Its
/// <c>match()</c>/<c>search()</c> build a backtracking <see cref="Regex"/> with no timeout from the
/// pattern (which may come from the document), and throw out of evaluation on an invalid one.
/// This file is linked into Strata.Dsl, which evaluates JSONPath bindings too.
/// </remarks>
internal static class JsonPathGuard
{
    /// <summary>The limits a path is checked against: the defaults, or a caller's
    /// <c>JsonPathLimits</c> (Strata.JsonPath).</summary>
    /// <param name="MaxNesting">The deepest nesting of <c>(</c> and <c>[</c> a path may have.</param>
    /// <param name="MaxDescendantSegments">The most descendant segments (<c>..</c>) a path may have, filters included.</param>
    /// <param name="MaxLogicalOperators">The most logical operators (<c>&amp;&amp;</c>, <c>||</c>, <c>!</c>) a path may have.</param>
    /// <param name="MaxSegments">The most segments (counted as <c>.</c> and <c>[</c>) a path may have, filters included.</param>
    /// <param name="MaxFanOut">The largest product of the selector counts of the bracketed selector
    /// lists (<c>[a,b,c]</c> counts 3): a list of n selectors can multiply the result by n.</param>
    internal readonly record struct Limits(
        int MaxNesting,
        int MaxDescendantSegments,
        int MaxLogicalOperators,
        int MaxSegments,
        int MaxFanOut)
    {
        public static Limits Default { get; } = new(
            DefaultMaxNesting,
            DefaultMaxDescendantSegments,
            DefaultMaxLogicalOperators,
            DefaultMaxSegments,
            DefaultMaxFanOut);
    }

    internal const int DefaultMaxNesting = 12;
    internal const int DefaultMaxDescendantSegments = 2;
    internal const int DefaultMaxLogicalOperators = 64;
    internal const int DefaultMaxSegments = 128;
    internal const int DefaultMaxFanOut = 16;

    /// <summary>The deepest document evaluated; a deeper one matches nothing.</summary>
    internal const int MaxDocumentDepth = 256;

    private static readonly object RegisterLock = new();
    private static bool s_registered;

    /// <summary>Parse <paramref name="source"/> within the default limits, or throw a <see cref="FormatException"/>.</summary>
    public static Json.Path.JsonPath Parse(string source) => Parse(source, Limits.Default);

    /// <summary>Parse <paramref name="source"/> within <paramref name="limits"/>, or throw a <see cref="FormatException"/>.</summary>
    public static Json.Path.JsonPath Parse(string source, Limits limits)
    {
        ArgumentNullException.ThrowIfNull(source);
        CheckLimits(source, limits);
        EnsureSafeFunctions();
        try
        {
            return Json.Path.JsonPath.Parse(source);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // PathParseException, and whatever else a malformed path makes the parser throw.
            throw new FormatException($"Invalid JSONPath selector: '{Excerpt(source)}'. {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Evaluate <paramref name="path"/> against <paramref name="root"/>; <see langword="null"/>
    /// (nothing matches) when the document is deeper than <see cref="MaxDocumentDepth"/> or the
    /// evaluation fails.
    /// </summary>
    public static PathResult? Evaluate(Json.Path.JsonPath path, JsonNode? root)
    {
        if (Depth(root) > MaxDocumentDepth)
        {
            return null;
        }

        try
        {
            return path.Evaluate(root);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>The height of a JSON tree (a lone value is 1), measured without recursion and
    /// without walking past <see cref="MaxDocumentDepth"/> + 1.</summary>
    internal static int Depth(JsonNode? root)
    {
        if (root is null)
        {
            return 0;
        }

        var max = 0;
        var pending = new Stack<(JsonNode Node, int Depth)>();
        pending.Push((root, 1));
        while (pending.Count > 0)
        {
            var (node, depth) = pending.Pop();
            if (depth > max)
            {
                max = depth;
                if (max > MaxDocumentDepth)
                {
                    return max;
                }
            }

            switch (node)
            {
                case JsonObject obj:
                    foreach (var (_, child) in obj)
                    {
                        if (child is not null)
                        {
                            pending.Push((child, depth + 1));
                        }
                    }

                    break;
                case JsonArray arr:
                    foreach (var child in arr)
                    {
                        if (child is not null)
                        {
                            pending.Push((child, depth + 1));
                        }
                    }

                    break;
            }
        }

        return max;
    }

    /// <summary>Reject a path past any limit, scanning outside string literals.</summary>
    internal static void CheckLimits(string source) => CheckLimits(source, Limits.Default);

    /// <summary>Reject a path past any of <paramref name="limits"/>, scanning outside string literals.</summary>
    internal static void CheckLimits(string source, Limits limits)
    {
        var (maxNesting, maxDescendantSegments, maxLogicalOperators, maxSegments, maxFanOut) = limits;
        var openers = new Stack<(char Opener, int Commas)>();
        var descendants = 0;
        var operators = 0;
        var segments = 0;
        long fanOut = 1;
        for (var i = 0; i < source.Length; i++)
        {
            var c = source[i];
            switch (c)
            {
                case '\'' or '"':
                    for (i++; i < source.Length && source[i] != c; i++)
                    {
                        if (source[i] == '\\')
                        {
                            i++;
                        }
                    }

                    continue;
                case '(' or '[':
                    if (c == '[')
                    {
                        segments++;
                    }

                    openers.Push((c, 0));
                    if (openers.Count > maxNesting)
                    {
                        throw Limit(source, $"it nests '(' and '[' more than {maxNesting} deep");
                    }

                    break;
                case ')' or ']':
                    if (openers.Count > 0)
                    {
                        var (opener, commas) = openers.Pop();
                        if (opener == '[')
                        {
                            fanOut *= commas + 1;
                            if (fanOut > maxFanOut)
                            {
                                throw Limit(source, $"its selector lists multiply the result by more than {maxFanOut}");
                            }
                        }
                    }

                    break;
                case ',':
                    if (openers.Count > 0)
                    {
                        var (opener, commas) = openers.Pop();
                        openers.Push((opener, commas + 1));
                    }

                    break;
                case '.':
                    if (i + 1 < source.Length && source[i + 1] == '.')
                    {
                        i++;
                        if (++descendants > maxDescendantSegments)
                        {
                            throw Limit(source, $"it has more than {maxDescendantSegments} descendant segments ('..')");
                        }
                    }

                    segments++;
                    break;
                case '&' or '|':
                    if (i + 1 < source.Length && source[i + 1] == c)
                    {
                        i++;
                        operators++;
                    }

                    break;
                case '!':
                    if (i + 1 >= source.Length || source[i + 1] != '=')
                    {
                        operators++;
                    }

                    break;
            }

            if (operators > maxLogicalOperators)
            {
                throw Limit(source, $"it has more than {maxLogicalOperators} logical operators");
            }

            if (segments > maxSegments)
            {
                throw Limit(source, $"it has more than {maxSegments} segments");
            }
        }
    }

    private static FormatException Limit(string source, string why)
        => new($"Invalid JSONPath selector: '{Excerpt(source)}': {why}.");

    private static string Excerpt(string source) => source.Length <= 80 ? source : source[..79] + "…";

    /// <summary>
    /// Replace JsonPath.Net's <c>match()</c> and <c>search()</c> (process-wide: the function
    /// repository is static) with the same functions on a linear-time engine.
    /// </summary>
    internal static void EnsureSafeFunctions()
    {
        if (Volatile.Read(ref s_registered))
        {
            return;
        }

        lock (RegisterLock)
        {
            if (!s_registered)
            {
                FunctionRepository.Register(new SafeMatchFunction(), typeof(SafeMatchFunction));
                FunctionRepository.Register(new SafeSearchFunction(), typeof(SafeSearchFunction));
                Volatile.Write(ref s_registered, true);
            }
        }
    }

    private static readonly ConcurrentDictionary<(string Pattern, bool Whole), Regex?> s_regexes = new();

    /// <summary>
    /// An I-Regexp (RFC 9485) <paramref name="pattern"/> as a .NET regex on the
    /// <see cref="RegexOptions.NonBacktracking"/> engine (linear in the input, no timeout
    /// needed), or <see langword="null"/> if it is not one (RFC 9535 §2.4.6/§2.4.7: then the
    /// function's result is false).
    /// </summary>
    internal static Regex? Compile(string pattern, bool whole)
    {
        if (s_regexes.TryGetValue((pattern, whole), out var cached))
        {
            return cached;
        }

        Regex? regex;
        try
        {
            var translated = Translate(pattern);
            regex = new Regex(
                whole ? $@"\A(?:{translated})\z" : translated,
                RegexOptions.NonBacktracking | RegexOptions.CultureInvariant,
                Regex.InfiniteMatchTimeout);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            regex = null;
        }

        if (s_regexes.Count >= 256)
        {
            s_regexes.Clear(); // patterns may come from the document: keep the cache bounded
        }

        s_regexes[(pattern, whole)] = regex;
        return regex;
    }

    /// <summary>
    /// I-Regexp's <c>.</c> is any code point but CR and LF; .NET's matches one UTF-16 unit, so it
    /// is spelled out to take a surrogate pair whole (as JsonPath.Net does, minus its lookahead,
    /// which the linear engine does not support).
    /// </summary>
    private static string Translate(string pattern)
    {
        var sb = new StringBuilder(pattern.Length);
        var escaped = false;
        var inBrackets = false;
        foreach (var c in pattern)
        {
            if (!escaped && !inBrackets && c == '.')
            {
                sb.Append(@"(?:[^\n\r\p{Cs}]|\p{Cs}\p{Cs})");
                continue;
            }

            sb.Append(c);
            if (escaped)
            {
                escaped = false;
            }
            else if (c == '\\')
            {
                escaped = true;
            }
            else if (c == '[')
            {
                inBrackets = true;
            }
            else if (c == ']')
            {
                inBrackets = false;
            }
        }

        return sb.ToString();
    }

    /// <summary><c>match(value, pattern)</c>: the whole string matches.</summary>
    internal sealed class SafeMatchFunction : LogicalFunctionDefinition
    {
        public override string Name => "match";

        // JsonPath.Net finds the evaluator by reflection among public instance methods.
#pragma warning disable CA1822
        public bool Evaluate(JsonNode value, JsonNode pattern)
            => value is JsonValue v && v.TryGetValue<string>(out var text)
                && pattern is JsonValue p && p.TryGetValue<string>(out var regex)
                && Compile(regex, whole: true) is { } compiled
                && compiled.IsMatch(text);
#pragma warning restore CA1822
    }

    /// <summary><c>search(value, pattern)</c>: some substring matches.</summary>
    internal sealed class SafeSearchFunction : LogicalFunctionDefinition
    {
        public override string Name => "search";

        // JsonPath.Net finds the evaluator by reflection among public instance methods.
#pragma warning disable CA1822
        public bool Evaluate(JsonNode value, JsonNode pattern)
            => value is JsonValue v && v.TryGetValue<string>(out var text)
                && pattern is JsonValue p && p.TryGetValue<string>(out var regex)
                && Compile(regex, whole: false) is { } compiled
                && compiled.IsMatch(text);
#pragma warning restore CA1822
    }
}
