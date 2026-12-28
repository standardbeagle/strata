namespace Strata.JsonPath;

/// <summary>
/// The bounds a <see cref="JsonPathSelectorLanguage"/> checks a path against before JsonPath.Net
/// parses it. A path past any of them is a <see cref="FormatException"/>.
/// </summary>
/// <remarks>
/// <para>The defaults (<see cref="Default"/>) keep parsing and evaluating any path, including one from
/// an untrusted stylesheet, bounded in time and stack (spec §5.6). Raise a limit only for paths you
/// trust: JsonPath.Net's parser re-parses a nested filter once per alternative it tries, so parse
/// time roughly doubles per level of <see cref="MaxNesting"/>; each descendant segment
/// (<c>..</c>) multiplies evaluation by the document's size; and the fan-out multiplies the result.
/// <see cref="MaxNesting"/> is capped at <see cref="NestingCeiling"/> because JsonPath.Net recurses per
/// level and a stack overflow cannot be caught.</para>
/// <para>Immutable, so one instance may be shared by any number of languages and threads.</para>
/// <example>
/// <code>
/// var language = new JsonPathSelectorLanguage(new JsonPathLimits { MaxDescendantSegments = 3 });
/// var selector = language.Parse("$..a..b..c");
/// </code>
/// </example>
/// </remarks>
public sealed class JsonPathLimits
{
    /// <summary>The largest <see cref="MaxNesting"/> accepted.</summary>
    public const int NestingCeiling = 32;

    private readonly int _maxNesting = JsonPathGuard.DefaultMaxNesting;
    private readonly int _maxDescendantSegments = JsonPathGuard.DefaultMaxDescendantSegments;
    private readonly int _maxLogicalOperators = JsonPathGuard.DefaultMaxLogicalOperators;
    private readonly int _maxSegments = JsonPathGuard.DefaultMaxSegments;
    private readonly int _maxFanOut = JsonPathGuard.DefaultMaxFanOut;

    /// <summary>The defaults: nesting 12, descendant segments 2, logical operators 64, segments
    /// 128, fan-out 16.</summary>
    public static JsonPathLimits Default { get; } = new();

    /// <summary>The deepest nesting of <c>(</c> and <c>[</c> a path may have. Default 12.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set below 1 or above <see cref="NestingCeiling"/>.</exception>
    public int MaxNesting
    {
        get => _maxNesting;
        init => _maxNesting = InRange(value, 1, NestingCeiling);
    }

    /// <summary>The most descendant segments (<c>..</c>) a path may have, filters included. Default 2.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set below 0.</exception>
    public int MaxDescendantSegments
    {
        get => _maxDescendantSegments;
        init => _maxDescendantSegments = InRange(value, 0, int.MaxValue);
    }

    /// <summary>The most logical operators (<c>&amp;&amp;</c>, <c>||</c>, <c>!</c>) a path may have. Default 64.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set below 0.</exception>
    public int MaxLogicalOperators
    {
        get => _maxLogicalOperators;
        init => _maxLogicalOperators = InRange(value, 0, int.MaxValue);
    }

    /// <summary>The most segments (counted as <c>.</c> and <c>[</c>) a path may have, filters
    /// included. Default 128.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set below 1.</exception>
    public int MaxSegments
    {
        get => _maxSegments;
        init => _maxSegments = InRange(value, 1, int.MaxValue);
    }

    /// <summary>The largest product of the sizes of a path's bracketed selector lists
    /// (<c>[a,b,c]</c> is 3), each of which can multiply the result. Default 16.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Set below 1.</exception>
    public int MaxFanOut
    {
        get => _maxFanOut;
        init => _maxFanOut = InRange(value, 1, int.MaxValue);
    }

    internal JsonPathGuard.Limits ToGuard() => new(
        _maxNesting,
        _maxDescendantSegments,
        _maxLogicalOperators,
        _maxSegments,
        _maxFanOut);

    private static int InRange(int value, int min, int max)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(value, min);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value, max);
        return value;
    }
}
