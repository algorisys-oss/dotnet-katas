using Katas.Core.Models;
using Katas.Core.Services;
using Katas.Web.Components.Visuals;
using Xunit;

namespace Katas.Web.Tests;

/// <summary>
/// Integrity checks over the real <c>learn/</c> tree, so a broken kata fails the build
/// rather than rendering wrong in the browser.
/// </summary>
public class LearnContentTests
{
    private static readonly string Root = FindLearnRoot();
    private static readonly LearnCatalog Catalog = new(Root);

    private static string FindLearnRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "learn");
            if (Directory.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate the learn/ content root.");
    }

    public static TheoryData<string> AllKataIds()
    {
        var data = new TheoryData<string>();
        foreach (var k in Catalog.All) data.Add(k.Id);
        return data;
    }

    [Fact]
    public void Every_markdown_file_under_learn_is_loaded()
    {
        var onDisk = Directory
            .EnumerateFiles(Root, "*.md", SearchOption.AllDirectories)
            .Count(f => System.Text.RegularExpressions.Regex.IsMatch(
                Path.GetFileName(f), @"^\d{3}-.+\.md$"));

        Assert.Equal(onDisk, Catalog.All.Count);
    }

    [Fact]
    public void Kata_ids_are_unique()
    {
        var duplicates = Catalog.All
            .GroupBy(k => k.Id, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();

        Assert.Empty(duplicates);
    }

    [Fact]
    public void Every_visual_directive_names_a_registered_visualizer()
    {
        var unknown = Catalog.All
            .SelectMany(k => k.Visuals.Select(v => (k.Id, Key: v)))
            .Where(x => !VisualHost.KnownKeys.Contains(x.Key, StringComparer.OrdinalIgnoreCase))
            .Select(x => $"{x.Id} -> {x.Key}")
            .ToList();

        Assert.Empty(unknown);
    }

    [Fact]
    public void Every_registered_visualizer_is_used_by_at_least_one_kata()
    {
        var used = Catalog.All.SelectMany(k => k.Visuals).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unused = VisualHost.KnownKeys.Where(k => !used.Contains(k)).ToList();

        Assert.Empty(unused);
    }

    [Fact]
    public void Sequence_numbers_are_contiguous_from_one_within_each_phase()
    {
        foreach (var phase in Catalog.Phases)
            Assert.Equal(
                Enumerable.Range(1, phase.Katas.Count),
                phase.Katas.Select(k => k.Sequence));
    }

    [Theory]
    [MemberData(nameof(AllKataIds))]
    public void Kata_has_the_required_sections(string id)
    {
        var kata = Catalog.GetById(id)!;
        var body = kata.MarkdownBody;

        foreach (var section in new[] { "## Concept", "## Key Insight", "## Experiment",
                                        "## Expected Output", "## Challenge", "## Common Mistakes" })
            Assert.True(body.Contains(section, StringComparison.Ordinal),
                $"{id} is missing '{section}'");
    }

    [Theory]
    [MemberData(nameof(AllKataIds))]
    public void Kata_has_complete_metadata(string id)
    {
        var kata = Catalog.GetById(id)!;

        Assert.False(string.IsNullOrWhiteSpace(kata.Title));
        Assert.InRange(kata.EstimatedMinutes, 1, 120);
        Assert.NotEmpty(kata.Tags);
        Assert.StartsWith($"phase-{kata.Phase:00}/", kata.Id, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(AllKataIds))]
    public void Kata_prerequisites_point_at_katas_that_exist(string id)
    {
        var kata = Catalog.GetById(id)!;

        foreach (var prerequisite in kata.Prerequisites)
            Assert.True(Catalog.GetById(prerequisite) is not null,
                $"{id} lists unknown prerequisite '{prerequisite}'");
    }

    [Theory]
    [MemberData(nameof(AllKataIds))]
    public void Kata_exposes_runnable_experiment_code(string id)
    {
        var kata = Catalog.GetById(id)!;

        Assert.False(string.IsNullOrWhiteSpace(kata.ExperimentCode),
            $"{id} has no extractable C# under '## Experiment'");
    }

    [Theory]
    [MemberData(nameof(AllKataIds))]
    public void Kata_code_fences_are_balanced(string id)
    {
        var kata = Catalog.GetById(id)!;

        var fences = kata.MarkdownBody
            .Split('\n')
            .Count(l => l.TrimStart().StartsWith("```", StringComparison.Ordinal));

        Assert.True(fences % 2 == 0, $"{id} has an unclosed code fence ({fences} fence markers)");
    }
}
