using Katas.Core.Models;
using Katas.Core.Services;
using Xunit;

namespace Katas.Web.Tests;

public class KataBodyParserTests
{
    [Fact]
    public void Splits_prose_around_a_visual_directive()
    {
        var body = """
            ## Concept
            Before.

            :::visual thread-pool

            ## Experiment
            After.
            """;

        var segments = KataBodyParser.Parse(body);

        Assert.Collection(segments,
            s => Assert.Contains("Before.", Assert.IsType<KataSegment.Prose>(s).Markdown),
            s => Assert.Equal("thread-pool", Assert.IsType<KataSegment.Visual>(s).Key),
            s => Assert.Contains("After.", Assert.IsType<KataSegment.Prose>(s).Markdown));
    }

    [Fact]
    public void Parses_an_optional_caption_after_a_pipe()
    {
        var segments = KataBodyParser.Parse(":::visual race-condition | Two threads, one counter");

        var visual = Assert.IsType<KataSegment.Visual>(Assert.Single(segments));
        Assert.Equal("race-condition", visual.Key);
        Assert.Equal("Two threads, one counter", visual.Caption);
    }

    [Fact]
    public void Leaves_directives_inside_fenced_code_alone()
    {
        var body = """
            ## Concept
            ```markdown
            :::visual thread-pool
            ```
            """;

        var segments = KataBodyParser.Parse(body);

        var prose = Assert.IsType<KataSegment.Prose>(Assert.Single(segments));
        Assert.Contains(":::visual thread-pool", prose.Markdown);
    }

    [Fact]
    public void Ignores_a_directive_with_no_key()
    {
        var segments = KataBodyParser.Parse("text\n:::visual\nmore");

        var prose = Assert.IsType<KataSegment.Prose>(Assert.Single(segments));
        Assert.Contains(":::visual", prose.Markdown);
    }

    [Fact]
    public void Returns_nothing_for_an_empty_body()
    {
        Assert.Empty(KataBodyParser.Parse(""));
    }
}
