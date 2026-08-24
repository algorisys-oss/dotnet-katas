using System.Text.RegularExpressions;
using Katas.Core.Models;

namespace Katas.Core.Services;

/// <summary>
/// Loads the Core &amp; Advanced learning track from <c>learn/phase-XX-slug/NNN-title.md</c>.
/// Each phase folder may carry a README.md whose frontmatter names the phase; without one
/// the folder slug is title-cased.
/// </summary>
public sealed class LearnCatalog : ILearnCatalog
{
    private static readonly Regex PhaseFolder = new(@"^phase-(\d{2})-(.+)$", RegexOptions.Compiled);
    private static readonly Regex KataFile = new(@"^(\d{3})-(.+)\.md$", RegexOptions.Compiled);

    private readonly string _rootPath;
    private readonly FrontmatterParser _parser;

    private List<LearnPhase> _phases = new();
    private List<LearnKata> _katas = new();

    public LearnCatalog(string rootPath, FrontmatterParser? parser = null)
    {
        _rootPath = rootPath;
        _parser = parser ?? new FrontmatterParser();
        Reload();
    }

    public IReadOnlyList<LearnPhase> Phases => _phases;
    public IReadOnlyList<LearnKata> All => _katas;

    public LearnKata? GetById(string id) =>
        _katas.FirstOrDefault(k => k.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    public LearnPhase? GetPhase(int number) => _phases.FirstOrDefault(p => p.Number == number);

    public LearnKata? Next(LearnKata kata)
    {
        var i = IndexOf(kata);
        return i >= 0 && i + 1 < _katas.Count ? _katas[i + 1] : null;
    }

    public LearnKata? Previous(LearnKata kata)
    {
        var i = IndexOf(kata);
        return i > 0 ? _katas[i - 1] : null;
    }

    public IReadOnlyList<LearnKata> Search(string? term)
    {
        if (string.IsNullOrWhiteSpace(term)) return _katas;
        var s = term.Trim();
        return _katas.Where(k =>
            k.Title.Contains(s, StringComparison.OrdinalIgnoreCase) ||
            k.Id.Contains(s, StringComparison.OrdinalIgnoreCase) ||
            k.Tags.Any(t => t.Contains(s, StringComparison.OrdinalIgnoreCase))).ToList();
    }

    public IReadOnlyList<string> AllTags() => _katas
        .SelectMany(k => k.Tags)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
        .ToList();

    private int IndexOf(LearnKata kata) =>
        _katas.FindIndex(k => k.Id.Equals(kata.Id, StringComparison.OrdinalIgnoreCase));

    public void Reload()
    {
        var phases = new List<LearnPhase>();

        if (!Directory.Exists(_rootPath))
        {
            _phases = phases;
            _katas = new List<LearnKata>();
            return;
        }

        foreach (var dir in Directory.EnumerateDirectories(_rootPath).OrderBy(d => d, StringComparer.Ordinal))
        {
            var folderName = Path.GetFileName(dir);
            var m = PhaseFolder.Match(folderName);
            if (!m.Success) continue;

            var number = int.Parse(m.Groups[1].Value);
            var slug = folderName;
            var (title, summary) = ReadPhaseHeader(dir, m.Groups[2].Value);

            var katas = new List<LearnKata>();
            foreach (var file in Directory.EnumerateFiles(dir, "*.md").OrderBy(f => f, StringComparer.Ordinal))
            {
                var fm = KataFile.Match(Path.GetFileName(file));
                if (!fm.Success) continue;

                var kata = TryLoadKata(file, number, int.Parse(fm.Groups[1].Value), slug, fm.Groups[2].Value);
                if (kata is not null) katas.Add(kata);
            }

            if (katas.Count == 0) continue;

            phases.Add(new LearnPhase
            {
                Number = number,
                Slug = slug,
                Title = title,
                Summary = summary,
                Katas = katas.OrderBy(k => k.Sequence).ToList()
            });
        }

        _phases = phases.OrderBy(p => p.Number).ToList();
        _katas = _phases.SelectMany(p => p.Katas).ToList();
    }

    private LearnKata? TryLoadKata(string file, int phaseFromFolder, int seqFromFile, string phaseSlug, string kataSlug)
    {
        string raw;
        try { raw = File.ReadAllText(file); }
        catch { return null; }

        if (!raw.StartsWith("---", StringComparison.Ordinal)) return null;

        LearnFrontmatterDto dto;
        string body;
        try { (dto, body) = _parser.Parse<LearnFrontmatterDto>(raw); }
        catch { return null; }

        if (string.IsNullOrWhiteSpace(dto.Title)) return null;

        var difficulty = Enum.TryParse<LearnDifficulty>(dto.Difficulty, ignoreCase: true, out var d)
            ? d
            : LearnDifficulty.Intermediate;

        return new LearnKata
        {
            Id = string.IsNullOrWhiteSpace(dto.Id) ? $"{phaseSlug}/{seqFromFile:000}-{kataSlug}" : dto.Id.Trim(),
            Title = dto.Title.Trim(),
            Phase = phaseFromFolder,
            Sequence = dto.Sequence > 0 ? dto.Sequence : seqFromFile,
            Difficulty = difficulty,
            Tags = dto.Tags.Where(t => !string.IsNullOrWhiteSpace(t)).ToList(),
            Prerequisites = dto.Prerequisites.Where(t => !string.IsNullOrWhiteSpace(t)).ToList(),
            EstimatedMinutes = dto.EstimatedMinutes,
            FilePath = file,
            MarkdownBody = body,
            Segments = KataBodyParser.Parse(body),
            ExperimentCode = ExperimentExtractor.Extract(body)
        };
    }

    private (string Title, string Summary) ReadPhaseHeader(string dir, string slugRemainder)
    {
        var readme = Path.Combine(dir, "README.md");
        if (File.Exists(readme))
        {
            try
            {
                var raw = File.ReadAllText(readme);
                if (raw.StartsWith("---", StringComparison.Ordinal))
                {
                    var (front, _) = _parser.Parse<PhaseFrontmatterDto>(raw);
                    if (!string.IsNullOrWhiteSpace(front.Title))
                        return (front.Title.Trim(), front.Summary?.Trim() ?? "");
                }
            }
            catch { /* fall through to the derived title */ }
        }

        return (TitleCase(slugRemainder), "");
    }

    private static string TitleCase(string slug) => string.Join(
        ' ',
        slug.Split('-', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.Length <= 2 ? w : char.ToUpperInvariant(w[0]) + w[1..]));
}
