using Katas.Core.Models;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Katas.Core.Services;

public sealed class FrontmatterParser
{
    private static readonly IDeserializer Yaml = new DeserializerBuilder()
        .WithNamingConvention(UnderscoredNamingConvention.Instance)
        .IgnoreUnmatchedProperties()
        .Build();

    public (FrontmatterDto Front, string Body) Parse(string markdown) => Parse<FrontmatterDto>(markdown);

    public (T Front, string Body) Parse<T>(string markdown) where T : class
    {
        var (yamlText, body) = Split(markdown);

        var dto = Yaml.Deserialize<T>(yamlText)
            ?? throw new FormatException("Empty or invalid YAML frontmatter.");

        return (dto, body);
    }

    private static (string Yaml, string Body) Split(string markdown)
    {
        if (!markdown.StartsWith("---", StringComparison.Ordinal))
            throw new FormatException("Missing YAML frontmatter (---) at the top of the file.");

        var endIdx = markdown.IndexOf("\n---", 3, StringComparison.Ordinal);
        if (endIdx < 0)
            throw new FormatException("Unterminated YAML frontmatter: missing closing ---.");

        var yamlText = markdown.Substring(3, endIdx - 3).Trim('\n', '\r');
        var afterFrontmatter = endIdx + "\n---".Length;
        var body = markdown[afterFrontmatter..].TrimStart('\r', '\n');

        return (yamlText, body);
    }
}

public sealed class FrontmatterDto
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Topic { get; set; } = "";
    public string? Subtopic { get; set; }
    public string Difficulty { get; set; } = "";
    public List<string> Companies { get; set; } = new();
    public List<string> Tags { get; set; } = new();

    [YamlMember(Alias = "estimated_minutes")]
    public int EstimatedMinutes { get; set; }
}
