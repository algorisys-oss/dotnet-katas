using Katas.Core.Models;
using Katas.Core.Services;
using Xunit;

namespace Katas.Web.Tests;

public class LearnCatalogTests : IDisposable
{
    private readonly string _root;

    public LearnCatalogTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "dotnet-katas-learn-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private void Kata(string phaseFolder, string file, string id, string title, int sequence,
                      string difficulty = "beginner", string body = "## Concept\nHello.")
    {
        var dir = Path.Combine(_root, phaseFolder);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, file), $"""
            ---
            id: "{id}"
            title: "{title}"
            sequence: {sequence}
            difficulty: "{difficulty}"
            tags: [alpha, beta]
            estimated_minutes: 12
            ---

            {body}
            """);
    }

    private void PhaseReadme(string phaseFolder, int phase, string title, string summary)
    {
        var dir = Path.Combine(_root, phaseFolder);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "README.md"), $"""
            ---
            phase: {phase}
            title: "{title}"
            summary: "{summary}"
            ---

            # {title}
            """);
    }

    [Fact]
    public void Groups_katas_into_ordered_phases()
    {
        PhaseReadme("phase-00-runtime", 0, "The Runtime", "what runs your code");
        Kata("phase-00-runtime", "001-jit.md", "phase-00/001-jit", "JIT", 1);
        Kata("phase-01-types", "002-boxing.md", "phase-01/002-boxing", "Boxing", 2);
        Kata("phase-01-types", "001-values.md", "phase-01/001-values", "Values", 1);

        var catalog = new LearnCatalog(_root);

        Assert.Equal(new[] { 0, 1 }, catalog.Phases.Select(p => p.Number));
        Assert.Equal("The Runtime", catalog.Phases[0].Title);
        Assert.Equal("what runs your code", catalog.Phases[0].Summary);
        Assert.Equal(new[] { "Values", "Boxing" }, catalog.Phases[1].Katas.Select(k => k.Title));
    }

    [Fact]
    public void Derives_a_phase_title_from_the_folder_when_there_is_no_readme()
    {
        Kata("phase-07-async-await", "001-a.md", "phase-07/001-a", "A", 1);

        var catalog = new LearnCatalog(_root);

        Assert.Equal("Async Await", Assert.Single(catalog.Phases).Title);
    }

    [Fact]
    public void Takes_the_phase_number_from_the_folder_not_the_frontmatter()
    {
        Kata("phase-05-threads", "001-a.md", "phase-05/001-a", "A", 1);

        var catalog = new LearnCatalog(_root);

        Assert.Equal(5, Assert.Single(catalog.All).Phase);
    }

    [Fact]
    public void Next_and_previous_walk_across_phase_boundaries()
    {
        Kata("phase-00-runtime", "001-a.md", "phase-00/001-a", "A", 1);
        Kata("phase-00-runtime", "002-b.md", "phase-00/002-b", "B", 2);
        Kata("phase-01-types", "001-c.md", "phase-01/001-c", "C", 1);

        var catalog = new LearnCatalog(_root);
        var b = catalog.GetById("phase-00/002-b")!;

        Assert.Equal("A", catalog.Previous(b)!.Title);
        Assert.Equal("C", catalog.Next(b)!.Title);
        Assert.Null(catalog.Previous(catalog.All[0]));
        Assert.Null(catalog.Next(catalog.All[^1]));
    }

    [Fact]
    public void Exposes_visual_keys_referenced_by_the_body()
    {
        Kata("phase-05-threads", "001-a.md", "phase-05/001-a", "A", 1,
            body: "## Concept\ntext\n\n:::visual thread-pool\n\n## Experiment\nmore");

        var catalog = new LearnCatalog(_root);

        Assert.Equal(new[] { "thread-pool" }, Assert.Single(catalog.All).Visuals);
    }

    [Fact]
    public void Skips_files_that_do_not_match_the_kata_naming_pattern()
    {
        Kata("phase-00-runtime", "001-a.md", "phase-00/001-a", "A", 1);
        File.WriteAllText(Path.Combine(_root, "phase-00-runtime", "notes.md"), "---\ntitle: \"x\"\n---\nbody");

        var catalog = new LearnCatalog(_root);

        Assert.Single(catalog.All);
    }

    [Fact]
    public void Skips_a_malformed_kata_without_failing_the_load()
    {
        Kata("phase-00-runtime", "001-a.md", "phase-00/001-a", "A", 1);
        File.WriteAllText(Path.Combine(_root, "phase-00-runtime", "002-broken.md"), "no frontmatter here");

        var catalog = new LearnCatalog(_root);

        Assert.Single(catalog.All);
    }

    [Fact]
    public void Search_matches_title_id_and_tags()
    {
        Kata("phase-00-runtime", "001-a.md", "phase-00/001-a", "Threads and Pools", 1);
        Kata("phase-00-runtime", "002-b.md", "phase-00/002-b", "Something Else", 2);

        var catalog = new LearnCatalog(_root);

        Assert.Single(catalog.Search("threads"));
        Assert.Single(catalog.Search("002-b"));
        Assert.Equal(2, catalog.Search("alpha").Count);
        Assert.Equal(2, catalog.Search(null).Count);
    }

    [Fact]
    public void Returns_an_empty_catalog_when_the_root_is_missing()
    {
        var catalog = new LearnCatalog(Path.Combine(_root, "does-not-exist"));

        Assert.Empty(catalog.Phases);
        Assert.Empty(catalog.All);
    }

    [Fact]
    public void Falls_back_to_intermediate_for_an_unrecognised_difficulty()
    {
        Kata("phase-00-runtime", "001-a.md", "phase-00/001-a", "A", 1, difficulty: "wizard");

        var catalog = new LearnCatalog(_root);

        Assert.Equal(LearnDifficulty.Intermediate, Assert.Single(catalog.All).Difficulty);
    }
}
