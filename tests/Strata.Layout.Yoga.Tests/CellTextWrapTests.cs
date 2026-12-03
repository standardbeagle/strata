namespace Strata.Layout.Yoga.Tests;

/// <summary>
/// <see cref="CellText.Wrap"/> gives the lines a renderer draws, and <see cref="CellText.Measure"/>
/// counts exactly those lines, so a measured box fits what is drawn in it.
/// </summary>
public sealed class CellTextWrapTests
{
    [Theory]
    [InlineData("hello world", 5, new[] { "hello", "world" })]
    [InlineData("hello world", 11, new[] { "hello world" })]
    [InlineData("a  b", 2, new[] { "a", "b" })]
    [InlineData("abcdefgh", 3, new[] { "abc", "def", "gh" })]
    [InlineData("  indented text", 8, new[] { "  ", "indented", "text" })]
    [InlineData("one\ntwo three", 5, new[] { "one", "two", "three" })]
    [InlineData("中文字", 4, new[] { "中文", "字" })]
    [InlineData("a\tb", null, new[] { "a       b" })]
    public void Wrap_returns_the_drawn_lines(string text, int? width, string[] expected)
        => CellText.Wrap(text, width).Should().Equal(expected);

    [Theory]
    [InlineData("")]
    [InlineData("hello world")]
    [InlineData("the quick brown fox jumps over the lazy dog")]
    [InlineData("       ")]
    [InlineData("  lead and   gaps  ")]
    [InlineData("supercalifragilistic word")]
    [InlineData("中文字 wide é combining\ttab")]
    [InlineData("multi\nline\n\ntext with words")]
    public void Measure_counts_the_wrapped_lines(string text)
    {
        foreach (int? width in new int?[] { null, 1, 2, 3, 5, 8, 13, 40 })
        {
            var lines = CellText.Wrap(text, width);
            var expected = lines.Count == 0 ? (0, 0) : (lines.Max(l => CellText.Width(l)), lines.Count);
            CellText.Measure(text, width).Should().Be(expected, $"width {width?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "none"}");
        }
    }
}
