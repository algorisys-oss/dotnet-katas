namespace Katas.Core.Models;

public enum Topic
{
    Core,
    WebApi,
    Data,
    PatternsDsaPerf,
    Architecture
}

public static class TopicExtensions
{
    public static string ToSlug(this Topic topic) => topic switch
    {
        Topic.Core => "core",
        Topic.WebApi => "web-api",
        Topic.Data => "data",
        Topic.PatternsDsaPerf => "patterns-dsa-perf",
        Topic.Architecture => "architecture",
        _ => throw new ArgumentOutOfRangeException(nameof(topic))
    };

    public static string DisplayName(this Topic topic) => topic switch
    {
        Topic.Core => "Core",
        Topic.WebApi => "Web + API",
        Topic.Data => "Data",
        Topic.PatternsDsaPerf => "Patterns / DSA / Perf",
        Topic.Architecture => "Architecture",
        _ => throw new ArgumentOutOfRangeException(nameof(topic))
    };

    public static bool TryParseSlug(string slug, out Topic topic)
    {
        switch (slug)
        {
            case "core": topic = Topic.Core; return true;
            case "web-api": topic = Topic.WebApi; return true;
            case "data": topic = Topic.Data; return true;
            case "patterns-dsa-perf": topic = Topic.PatternsDsaPerf; return true;
            case "architecture": topic = Topic.Architecture; return true;
            default: topic = default; return false;
        }
    }
}
