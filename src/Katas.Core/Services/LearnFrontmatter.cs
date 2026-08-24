using YamlDotNet.Serialization;

namespace Katas.Core.Services;

public sealed class LearnFrontmatterDto
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public int Phase { get; set; }
    public int Sequence { get; set; }
    public string Difficulty { get; set; } = "";
    public List<string> Tags { get; set; } = new();
    public List<string> Prerequisites { get; set; } = new();

    [YamlMember(Alias = "estimated_minutes")]
    public int EstimatedMinutes { get; set; }
}

public sealed class PhaseFrontmatterDto
{
    public int Phase { get; set; }
    public string Title { get; set; } = "";
    public string Summary { get; set; } = "";
}
