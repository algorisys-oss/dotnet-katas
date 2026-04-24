using Solution;
using Xunit;

namespace Tests;

public class CsvParserTests
{
    [Fact]
    public void Parses_three_integers()
    {
        var (a, b, c) = CsvParser.Parse("12,34,56");
        Assert.Equal((12, 34, 56), (a, b, c));
    }

    [Fact]
    public void Parses_from_span()
    {
        var (a, b, c) = CsvParser.Parse("12,34,56".AsSpan());
        Assert.Equal((12, 34, 56), (a, b, c));
    }

    [Fact]
    public void Parses_negative_numbers()
    {
        var (a, b, c) = CsvParser.Parse("-1,0,42");
        Assert.Equal((-1, 0, 42), (a, b, c));
    }

    [Fact]
    public void Parse_throws_on_missing_comma()
    {
        Assert.Throws<FormatException>(() => CsvParser.Parse("12,34"));
        Assert.Throws<FormatException>(() => CsvParser.Parse("1234"));
    }

    [Fact]
    public void TryParse_reports_false_on_bad_input_without_throwing()
    {
        Assert.False(CsvParser.TryParse("x,y,z".AsSpan(), out _));
        Assert.False(CsvParser.TryParse("1,2".AsSpan(), out _));
        Assert.True(CsvParser.TryParse("1,2,3".AsSpan(), out var ok));
        Assert.Equal((1, 2, 3), ok);
    }

    [Fact]
    public void Broken_and_fixed_agree_on_happy_path()
    {
        var line = "99,88,77";
        Assert.Equal(CsvParser.ParseBroken(line), CsvParser.Parse(line));
    }
}
