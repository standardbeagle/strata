using System.Globalization;

namespace Strata.Css;

/// <summary>
/// An operand of a numeric comparison. An integer or a decimal keeps its exact value, so two 64-bit
/// ids that round to the same <see cref="double"/> stay different; a <see cref="double"/> or
/// <see cref="float"/> operand makes the comparison one of doubles.
/// </summary>
internal readonly struct ExactNumber
{
    /// <summary>Any number of this many digits, wherever its decimal point is, is a
    /// <see cref="decimal"/>; parsing a longer one would round it.</summary>
    private const int MaxExactDigits = 28;

    private readonly bool _isExact;
    private readonly decimal _exact;
    private readonly double _approximate;

    private ExactNumber(decimal exact, double approximate)
    {
        _isExact = true;
        _exact = exact;
        _approximate = approximate;
    }

    private ExactNumber(double value)
    {
        _isExact = false;
        _exact = 0;
        _approximate = value;
    }

    public static ExactNumber FromDouble(double value) => new(value);

    /// <summary>The value of a CLR number, or <see langword="false"/> for anything else.</summary>
    public static bool TryFrom(object? value, out ExactNumber number)
    {
        switch (value)
        {
            case int or long or short or sbyte or byte or uint or ulong or ushort or decimal:
                number = new ExactNumber(
                    Convert.ToDecimal(value, CultureInfo.InvariantCulture),
                    Convert.ToDouble(value, CultureInfo.InvariantCulture));
                return true;
            case double d:
                number = new ExactNumber(d);
                return true;
            case float f:
                number = new ExactNumber(f);
                return true;
            default:
                number = default;
                return false;
        }
    }

    /// <summary>Read a number in the invariant culture. It is exact when it is written without an
    /// exponent and in at most <see cref="MaxExactDigits"/> digits.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, out ExactNumber number)
    {
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var approximate))
        {
            number = default;
            return false;
        }

        var digits = 0;
        foreach (var c in text)
        {
            if (char.IsAsciiDigit(c))
            {
                digits++;
            }
        }

        number = digits <= MaxExactDigits
            && decimal.TryParse(text, NumberStyles.Float & ~NumberStyles.AllowExponent, CultureInfo.InvariantCulture, out var exact)
                ? new ExactNumber(exact, approximate)
                : new ExactNumber(approximate);
        return true;
    }

    /// <summary>Negative, zero or positive as <paramref name="left"/> is less than, equal to or
    /// greater than <paramref name="right"/>; <see langword="null"/> (which no comparison with a
    /// constant accepts) when either is NaN.</summary>
    public static int? Compare(ExactNumber left, ExactNumber right)
    {
        if (left._isExact && right._isExact)
        {
            return decimal.Compare(left._exact, right._exact);
        }

        var (l, r) = (left._approximate, right._approximate);
        return l < r ? -1 : l > r ? 1 : l == r ? 0 : null;
    }
}
