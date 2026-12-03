using System.Text;

namespace Strata.Css;

/// <summary>How bad a <see cref="CssDiagnostic"/> is.</summary>
public enum CssDiagnosticSeverity
{
    /// <summary>The text is not valid CSS for this registry; the parser dropped or repaired something.</summary>
    Error,

    /// <summary>The text is valid, but probably not what the author meant. Nothing was dropped.</summary>
    Warning,
}

/// <summary>
/// A problem found while parsing CSS, located in the source it came from.
/// </summary>
/// <param name="Source">The name of the source the problem is in (a file path, a label), or
/// <see langword="null"/> when the text was parsed without one.</param>
/// <param name="Line">1-based line of the offending text.</param>
/// <param name="Column">1-based column, in UTF-16 code units, of the offending text.</param>
/// <param name="Offset">Zero-based offset of the offending text into its source, in UTF-16 code units.</param>
/// <param name="Length">Length of the offending text, in UTF-16 code units (0 for a problem at a point,
/// such as an empty selector).</param>
/// <param name="Severity">Whether this is an error or a warning.</param>
/// <param name="Message">What is wrong, e.g. <c>Unknown property 'colr'</c>. A selector or value quoted
/// in it is cut to about 80 characters.</param>
/// <param name="Recovery">What the parser did about it, e.g. <c>the declaration was ignored</c>, or
/// <see langword="null"/> when it did nothing (a strict parse, a selector parsed on its own).</param>
public sealed record CssDiagnostic(
    string? Source,
    int Line,
    int Column,
    int Offset,
    int Length,
    CssDiagnosticSeverity Severity,
    string Message,
    string? Recovery)
{
    /// <summary>
    /// <c>source:line:column: message</c>, or <c>line:column: message</c> without a source: the
    /// shape editors and terminals link to. <see cref="Recovery"/> is not included.
    /// </summary>
    /// <returns>The formatted diagnostic.</returns>
    public override string ToString()
        => Source is null ? $"{Line}:{Column}: {Message}" : $"{Source}:{Line}:{Column}: {Message}";
}

/// <summary>One stylesheet text to parse, with the name its diagnostics report it under.</summary>
/// <param name="Text">The CSS text.</param>
/// <param name="Name">The source's name (a file path, a label), or <see langword="null"/>.</param>
public sealed record CssSource(string Text, string? Name = null);

/// <summary>
/// What <see cref="CssStylesheetParser.Parse(string, string?)"/> produced: the stylesheet, built
/// from everything that parsed, and every problem it recovered from.
/// </summary>
public sealed class CssParseResult
{
    internal CssParseResult(IStylesheet stylesheet, IReadOnlyList<CssDiagnostic> diagnostics)
    {
        Stylesheet = stylesheet;
        Diagnostics = diagnostics;
    }

    /// <summary>The stylesheet. A bad declaration, rule or at-rule is missing from it; the rest applies.</summary>
    public IStylesheet Stylesheet { get; }

    /// <summary>Each problem, in source order (and, for several sources, in the order they were given). Empty for a clean sheet.</summary>
    public IReadOnlyList<CssDiagnostic> Diagnostics { get; }

    /// <summary>Whether any diagnostic is a <see cref="CssDiagnosticSeverity.Error"/>.</summary>
    public bool HasErrors => Diagnostics.Any(d => d.Severity == CssDiagnosticSeverity.Error);

    /// <summary>
    /// Throw a <see cref="CssParseException"/> for the first error, if there is one; otherwise return
    /// the stylesheet. For a caller that treats any mistake in a sheet as fatal but still wants
    /// every problem in <see cref="Diagnostics"/> first (unlike <see cref="CssParseOptions.Strict"/>,
    /// which stops at the first).
    /// </summary>
    /// <returns><see cref="Stylesheet"/>, when no diagnostic is an error (warnings do not throw).</returns>
    /// <exception cref="CssParseException">The sheet has an error.</exception>
    public IStylesheet ThrowIfErrors()
    {
        foreach (var d in Diagnostics)
        {
            if (d.Severity == CssDiagnosticSeverity.Error)
            {
                throw new CssParseException(d);
            }
        }

        return Stylesheet;
    }
}

/// <summary>
/// Options for <see cref="CssStylesheetParser"/>. Immutable once built (init-only properties);
/// one instance may be shared by several parsers.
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

    /// <summary>
    /// Property names (ASCII case-insensitive, whatever comparer the set has) whose declarations
    /// are dropped without a diagnostic, registered or not. For a sheet shared with another
    /// consumer that reads properties this registry does not have (e.g. <c>command:</c>).
    /// <see langword="null"/> (the default) ignores nothing. The parser copies the set when it
    /// is constructed.
    /// </summary>
    public IReadOnlySet<string>? IgnoredProperties { get; init; }
}

/// <summary>
/// A CSS syntax or validation error with its location. Thrown by
/// <see cref="CssSelectorLanguage.Parse"/> for a bad selector, by
/// <see cref="CssStylesheetParser"/> in <see cref="CssParseOptions.Strict"/> mode, and by
/// <see cref="CssParseResult.ThrowIfErrors"/>.
/// </summary>
public sealed class CssParseException : FormatException
{
    /// <summary>Create an exception for <paramref name="diagnostic"/>; its message is the diagnostic's <c>ToString()</c>.</summary>
    /// <param name="diagnostic">The problem.</param>
    /// <exception cref="ArgumentNullException"><paramref name="diagnostic"/> is <see langword="null"/>.</exception>
    public CssParseException(CssDiagnostic diagnostic)
        : this(diagnostic, (diagnostic ?? throw new ArgumentNullException(nameof(diagnostic))).ToString())
    {
    }

    internal CssParseException(CssDiagnostic diagnostic, string message)
        : base(message)
    {
        Diagnostic = diagnostic;
    }

    /// <summary>The problem, with its source, location and extent.</summary>
    public CssDiagnostic Diagnostic { get; }

    /// <summary>The error without its location (<see cref="CssDiagnostic.Message"/>).</summary>
    public string Reason => Diagnostic.Message;

    /// <summary>Zero-based offset into the parsed text (<see cref="CssDiagnostic.Offset"/>).</summary>
    public int Position => Diagnostic.Offset;

    /// <summary>1-based line (<see cref="CssDiagnostic.Line"/>).</summary>
    public int Line => Diagnostic.Line;

    /// <summary>1-based column, in UTF-16 code units (<see cref="CssDiagnostic.Column"/>).</summary>
    public int Column => Diagnostic.Column;
}

/// <summary>Short, one-line excerpts of source text for diagnostic messages.</summary>
internal static class CssExcerpt
{
    /// <summary>The longest excerpt, in characters, the ellipsis included.</summary>
    public const int MaxLength = 80;

    /// <summary>
    /// <paramref name="text"/> on one line (each run of whitespace becomes one space), cut to
    /// <see cref="MaxLength"/> characters with a trailing ellipsis. Reads only as much of
    /// <paramref name="text"/> as it keeps, so a 100k-character selector costs nothing.
    /// </summary>
    public static string Of(string text)
    {
        // Collect up to one character more than fits, to know whether anything was cut.
        var sb = new StringBuilder(Math.Min(text.Length, MaxLength + 1));
        var space = false;
        for (var i = 0; i < text.Length && sb.Length <= MaxLength; i++)
        {
            var c = text[i];
            if (char.IsWhiteSpace(c))
            {
                space = true;
                continue;
            }

            if (space && sb.Length > 0)
            {
                sb.Append(' ');
            }

            space = false;
            sb.Append(c);
        }

        if (sb.Length > MaxLength)
        {
            sb.Length = MaxLength - 1;
            sb.Append('…');
        }

        return sb.ToString();
    }

    /// <summary>Each '…'-quoted run longer than <see cref="MaxLength"/> in <paramref name="message"/>, cut by <see cref="Of"/>.</summary>
    public static string ShortenQuoted(string message)
    {
        if (message.Length <= MaxLength + 2)
        {
            return message;
        }

        var sb = new StringBuilder();
        var i = 0;
        while (i < message.Length)
        {
            var open = message.IndexOf('\'', i);
            var close = open < 0 ? -1 : message.IndexOf('\'', open + 1);
            if (close < 0)
            {
                sb.Append(message, i, message.Length - i);
                break;
            }

            sb.Append(message, i, open + 1 - i);
            var quoted = message.Substring(open + 1, close - open - 1);
            sb.Append(quoted.Length > MaxLength ? Of(quoted) : quoted).Append('\'');
            i = close + 1;
        }

        return sb.ToString();
    }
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
