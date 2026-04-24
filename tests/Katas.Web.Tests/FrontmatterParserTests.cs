using Katas.Core.Services;
using Xunit;

namespace Katas.Web.Tests;

public class FrontmatterParserTests
{
    private readonly FrontmatterParser _parser = new();

    [Fact]
    public void Parses_all_fields_and_body()
    {
        var md = """
        ---
        id: core/001-demo
        title: "Demo kata"
        topic: core
        subtopic: async
        difficulty: mid
        companies: [Microsoft, Amazon]
        tags: [task, state-machine]
        estimated_minutes: 20
        ---

        ## Problem
        Hello world.
        """;

        var (front, body) = _parser.Parse(md);

        Assert.Equal("core/001-demo", front.Id);
        Assert.Equal("Demo kata", front.Title);
        Assert.Equal("core", front.Topic);
        Assert.Equal("async", front.Subtopic);
        Assert.Equal("mid", front.Difficulty);
        Assert.Equal(new[] { "Microsoft", "Amazon" }, front.Companies);
        Assert.Equal(new[] { "task", "state-machine" }, front.Tags);
        Assert.Equal(20, front.EstimatedMinutes);
        Assert.StartsWith("## Problem", body);
    }

    [Fact]
    public void Throws_when_frontmatter_missing()
    {
        var md = "## No frontmatter here";
        Assert.Throws<FormatException>(() => _parser.Parse(md));
    }

    [Fact]
    public void Throws_when_frontmatter_unterminated()
    {
        var md = "---\nid: x\nno closing marker\n";
        Assert.Throws<FormatException>(() => _parser.Parse(md));
    }

    [Fact]
    public void Ignores_unknown_fields()
    {
        var md = """
        ---
        id: core/002
        title: "x"
        topic: core
        difficulty: junior
        something_weird: true
        ---
        body
        """;

        var (front, _) = _parser.Parse(md);
        Assert.Equal("core/002", front.Id);
    }
}
