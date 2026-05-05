using Katas.Core.Models;
using Katas.Core.Services;
using Xunit;

namespace Katas.Web.Tests;

public class KataCatalogTests : IDisposable
{
    private readonly string _root;

    public KataCatalogTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "dotnet-katas-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private void Kata(string topic, string slug, string content) =>
        WriteReadme(topic, slug, content);

    private void WriteReadme(string topic, string slug, string content)
    {
        var folder = Path.Combine(_root, topic, slug);
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "README.md"), content);
    }

    private static string Make(string topic, string slug, string diff, string[] companies, string[] tags) => $$"""
        ---
        id: {{topic}}/{{slug}}
        title: "{{slug}}"
        topic: {{topic}}
        difficulty: {{diff}}
        companies: [{{string.Join(", ", companies)}}]
        tags: [{{string.Join(", ", tags)}}]
        estimated_minutes: 10
        ---
        body
        """;

    [Fact]
    public void Loads_all_valid_katas()
    {
        Kata("core", "001-a", Make("core", "001-a", "mid", new[] { "Microsoft" }, new[] { "async" }));
        Kata("web-api", "001-b", Make("web-api", "001-b", "senior", new[] { "Amazon" }, new[] { "di" }));
        Kata("data", "001-c", Make("data", "001-c", "junior", new[] { "Razorpay" }, new[] { "ef" }));

        var cat = new KataCatalog(_root);

        Assert.Equal(3, cat.All.Count);
    }

    [Fact]
    public void Skips_files_without_frontmatter()
    {
        Kata("core", "001-a", Make("core", "001-a", "mid", new[] { "MS" }, new[] { "x" }));
        Kata("core", "002-bad", "# just markdown, no frontmatter");

        var cat = new KataCatalog(_root);
        Assert.Single(cat.All);
    }

    [Fact]
    public void Filter_by_topic_difficulty_company()
    {
        Kata("core", "001", Make("core", "001", "mid", new[] { "Microsoft" }, new[] { "a" }));
        Kata("core", "002", Make("core", "002", "senior", new[] { "Amazon" }, new[] { "b" }));
        Kata("web-api", "001", Make("web-api", "001", "senior", new[] { "Microsoft" }, new[] { "c" }));

        var cat = new KataCatalog(_root);

        Assert.Equal(3, cat.Query(new KataFilter()).Count);
        Assert.Equal(2, cat.Query(new KataFilter(Topic: Topic.Core)).Count);
        Assert.Equal(2, cat.Query(new KataFilter(Difficulty: Difficulty.Senior)).Count);
        Assert.Equal(2, cat.Query(new KataFilter(Company: "Microsoft")).Count);
        Assert.Single(cat.Query(new KataFilter(Topic: Topic.Core, Difficulty: Difficulty.Senior)));
    }

    [Fact]
    public void Filter_by_tag_is_case_insensitive()
    {
        Kata("core", "001", Make("core", "001", "mid", Array.Empty<string>(), new[] { "async", "deferred" }));
        Kata("core", "002", Make("core", "002", "mid", Array.Empty<string>(), new[] { "Async" }));
        Kata("core", "003", Make("core", "003", "mid", Array.Empty<string>(), new[] { "linq" }));

        var cat = new KataCatalog(_root);

        Assert.Equal(2, cat.Query(new KataFilter(Tag: "async")).Count);
        Assert.Equal(2, cat.Query(new KataFilter(Tag: "ASYNC")).Count);
        Assert.Single(cat.Query(new KataFilter(Tag: "deferred")));
        Assert.Empty(cat.Query(new KataFilter(Tag: "missing")));
    }

    [Fact]
    public void Search_matches_title_or_tag()
    {
        Kata("core", "001-async-await", Make("core", "001-async-await", "senior", Array.Empty<string>(), new[] { "async" }));
        Kata("core", "002-linq", Make("core", "002-linq", "mid", Array.Empty<string>(), new[] { "linq", "deferred" }));

        var cat = new KataCatalog(_root);

        Assert.Single(cat.Query(new KataFilter(Search: "async")));
        Assert.Single(cat.Query(new KataFilter(Search: "deferred")));
        Assert.Equal(2, cat.Query(new KataFilter(Search: "01-")).Count + cat.Query(new KataFilter(Search: "02-")).Count);
    }

    [Fact]
    public void All_companies_and_tags_are_distinct_sorted()
    {
        Kata("core", "001", Make("core", "001", "mid", new[] { "Microsoft", "Amazon" }, new[] { "b", "a" }));
        Kata("core", "002", Make("core", "002", "mid", new[] { "Amazon", "Razorpay" }, new[] { "a", "c" }));

        var cat = new KataCatalog(_root);

        Assert.Equal(new[] { "Amazon", "Microsoft", "Razorpay" }, cat.AllCompanies());
        Assert.Equal(new[] { "a", "b", "c" }, cat.AllTags());
    }

    [Fact]
    public void Detects_Tests_project_path_when_present()
    {
        Kata("core", "001", Make("core", "001", "mid", Array.Empty<string>(), Array.Empty<string>()));
        var testsDir = Path.Combine(_root, "core", "001", "Tests");
        Directory.CreateDirectory(testsDir);
        File.WriteAllText(Path.Combine(testsDir, "Tests.csproj"), "<Project/>");

        var cat = new KataCatalog(_root);

        var k = Assert.Single(cat.All);
        Assert.NotNull(k.TestsProjectPath);
        Assert.EndsWith("Tests.csproj", k.TestsProjectPath);
    }
}
