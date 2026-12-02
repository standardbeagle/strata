namespace Strata.Css;

/// <summary>
/// A problem found while parsing CSS, located by 1-based line and column in the parsed text.
/// </summary>
/// <param name="Line">1-based line of the offending text.</param>
/// <param name="Column">1-based column (in UTF-16 code units) of the offending text.</param>
/// <param name="Message">What was wrong and what the parser did about it.</param>
public sealed record CssDiagnostic(int Line, int Column, string Message)
{
    /// <summary><c>line:column: message</c>, the conventional compiler-diagnostic shape.</summary>
    public override string ToString() => $"{Line}:{Column}: {Message}";
}

/// <summary>
/// Options for <see cref="CssStylesheetParser"/>.
/// </summary>
public sealed class CssParseOptions
{
    /// <summary>The default options: CSS error recovery (bad parts are dropped with a diagnostic).</summary>
    public static CssParseOptions Default { get; } = new();

    /// <summary>
    /// When <see langword="true"/>, the first problem throws a <see cref="CssParseException"/>
    /// instead of being recovered from. Use it for sheets where any mistake should stop the run
    /// (tests, CI, a linter). Default <see langword="false"/>: per CSS Syntax 3, an invalid
    /// declaration, selector or at-rule is dropped and the rest of the sheet still applies.
    /// </summary>
    public bool Strict { get; init; }
}

/// <summary>
/// A CSS syntax or validation error with its location. Thrown by
/// <see cref="CssSelectorLanguage.Parse"/> for a bad selector, and by
/// <see cref="CssStylesheetParser"/> in <see cref="CssParseOptions.Strict"/> mode.
/// </summary>
public sealed class CssParseException : FormatException
{
    /// <summary>Create an exception for <paramref name="reason"/> at a location.</summary>
    public CssParseException(string reason, int position, int line, int column)
        : this(reason, position, line, column, $"{line}:{column}: {reason}")
    {
    }

    internal CssParseException(string reason, int position, int line, int column, string message)
        : base(message)
    {
        Reason = reason;
        Position = position;
        Line = line;
        Column = column;
    }

    /// <summary>The error without its location.</summary>
    public string Reason { get; }

    /// <summary>Zero-based offset into the parsed text.</summary>
    public int Position { get; }

    /// <summary>1-based line.</summary>
    public int Line { get; }

    /// <summary>1-based column.</summary>
    public int Column { get; }

    /// <summary>The same problem as a <see cref="CssDiagnostic"/>.</summary>
    public CssDiagnostic ToDiagnostic() => new(Line, Column, Reason);
}

/// <summary>Maps offsets in a source text to 1-based line/column.</summary>
internal sealed class LineMap
{
    private readonly List<int> _lineStarts = new() { 0 };

    public LineMap(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                _lineStarts.Add(i + 1);
            }
            else if (text[i] == '\r' && (i + 1 >= text.Length || text[i + 1] != '\n'))
            {
                _lineStarts.Add(i + 1);
            }
        }
    }

    public (int Line, int Column) Locate(int offset)
    {
        var index = _lineStarts.BinarySearch(offset);
        if (index < 0)
        {
            index = ~index - 1;
        }

        return (index + 1, offset - _lineStarts[index] + 1);
    }
}
