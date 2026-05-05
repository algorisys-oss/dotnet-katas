using Katas.Core.Models;

namespace Katas.Core.Services;

public sealed class KataCatalog : IKataCatalog
{
    private readonly string _rootPath;
    private readonly FrontmatterParser _parser;
    private List<Kata> _katas = new();

    public KataCatalog(string rootPath, FrontmatterParser? parser = null)
    {
        _rootPath = rootPath;
        _parser = parser ?? new FrontmatterParser();
        Reload();
    }

    public IReadOnlyList<Kata> All => _katas;

    public Kata? GetById(string id) =>
        _katas.FirstOrDefault(k => k.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<Kata> Query(KataFilter filter)
    {
        IEnumerable<Kata> q = _katas;

        if (filter.Topic is { } topic)
            q = q.Where(k => k.Topic == topic);

        if (filter.Difficulty is { } diff)
            q = q.Where(k => k.Difficulty == diff);

        if (!string.IsNullOrWhiteSpace(filter.Company))
            q = q.Where(k => k.Companies.Any(c =>
                c.Equals(filter.Company, StringComparison.OrdinalIgnoreCase)));

        if (!string.IsNullOrWhiteSpace(filter.Tag))
            q = q.Where(k => k.Tags.Any(t =>
                t.Equals(filter.Tag, StringComparison.OrdinalIgnoreCase)));

        if (filter.Track is { } track)
            q = q.Where(k => Tracks.Matches(k, track));

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var s = filter.Search.Trim();
            q = q.Where(k =>
                k.Title.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                k.Id.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                k.Tags.Any(t => t.Contains(s, StringComparison.OrdinalIgnoreCase)));
        }

        return q
            .OrderBy(k => k.Topic)
            .ThenBy(k => k.Difficulty)
            .ThenBy(k => k.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public IReadOnlyList<string> AllCompanies() => _katas
        .SelectMany(k => k.Companies)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
        .ToList();

    public IReadOnlyList<string> AllTags() => _katas
        .SelectMany(k => k.Tags)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
        .ToList();

    public void Reload()
    {
        var loaded = new List<Kata>();

        if (!Directory.Exists(_rootPath))
        {
            _katas = loaded;
            return;
        }

        foreach (var readme in Directory.EnumerateFiles(_rootPath, "README.md", SearchOption.AllDirectories))
        {
            var folder = Path.GetDirectoryName(readme)!;
            var rel = Path.GetRelativePath(_rootPath, folder).Replace('\\', '/');
            if (rel.Count(c => c == '/') != 1) continue;

            string raw;
            try { raw = File.ReadAllText(readme); }
            catch { continue; }

            if (!raw.StartsWith("---", StringComparison.Ordinal)) continue;

            FrontmatterDto dto;
            string body;
            try
            {
                (dto, body) = _parser.Parse(raw);
            }
            catch
            {
                continue;
            }

            if (!TopicExtensions.TryParseSlug(dto.Topic, out var topic)) continue;
            if (!Enum.TryParse<Difficulty>(dto.Difficulty, ignoreCase: true, out var difficulty)) continue;

            var testsPath = Path.Combine(folder, "Tests");
            var testsProject = Directory.Exists(testsPath)
                ? Directory.EnumerateFiles(testsPath, "*.csproj").FirstOrDefault()
                : null;

            loaded.Add(new Kata
            {
                Id = string.IsNullOrWhiteSpace(dto.Id) ? rel : dto.Id,
                Title = dto.Title,
                Topic = topic,
                Subtopic = dto.Subtopic,
                Difficulty = difficulty,
                // YAML can produce nulls for unquoted reserved words like `null`. Filter them out at the boundary.
                Companies = dto.Companies.Where(c => !string.IsNullOrWhiteSpace(c)).ToList(),
                Tags = dto.Tags.Where(t => !string.IsNullOrWhiteSpace(t)).ToList(),
                EstimatedMinutes = dto.EstimatedMinutes,
                FolderPath = folder,
                ReadmePath = readme,
                TestsProjectPath = testsProject,
                MarkdownBody = body
            });
        }

        _katas = loaded;
    }
}
