namespace Katas.Core.Models;

public enum Track
{
    Beginner,
    Junior,
    MidSenior,
    SeniorLead,
    Architect
}

public sealed record TrackInfo(
    Track Track,
    string Slug,
    string Emoji,
    string Name,
    string YearsRange,
    string Focus,
    IReadOnlyList<string> Topics,
    IReadOnlyList<string> InterviewStyle);

public static class Tracks
{
    public static readonly TrackInfo Beginner = new(
        Track.Beginner, "beginner", "🟢", "Beginner / Fresher", "0–2 years",
        "Syntax + Fundamentals + Basic Problem Solving",
        new[]
        {
            "C# basics (types, loops, OOP)",
            "Basic .NET (Console + simple Web API)",
            "Collections, LINQ basics",
            "Exception handling",
            "Basic SQL (CRUD)",
            "Simple debugging"
        },
        new[] { "Write a function", "Explain OOP concepts", "Basic API creation" });

    public static readonly TrackInfo Junior = new(
        Track.Junior, "junior", "🟡", "Junior / Early Mid", "2–4 years",
        "Working Developer (Feature Builder)",
        new[]
        {
            "ASP.NET Core (Controllers, Middleware)",
            "Entity Framework Core",
            "Dependency Injection",
            "Async/Await (very important)",
            "REST API design basics",
            "Basic unit testing",
            "Git workflows"
        },
        new[] { "Build API endpoints", "Fix bugs", "Optimize queries", "Explain async flow" });

    public static readonly TrackInfo MidSenior = new(
        Track.MidSenior, "mid-senior", "🟠", "Mid / Senior Developer", "4–7 years",
        "Independent Developer + System Awareness",
        new[]
        {
            "Advanced LINQ & performance",
            "Memory management (GC basics)",
            "Multithreading & parallelism",
            "Caching (Redis)",
            "Logging, monitoring",
            "Clean architecture",
            "Design patterns (Factory, Strategy, etc.)",
            "API security (JWT, OAuth basics)"
        },
        new[] { "Design small systems", "Debug performance issues", "Refactor bad code", "Concurrency problems" });

    public static readonly TrackInfo SeniorLead = new(
        Track.SeniorLead, "senior-lead", "🔵", "Senior / Lead Engineer", "7–10 years",
        "Ownership + System Design + Mentorship",
        new[]
        {
            "System design (scalable APIs)",
            "Microservices architecture",
            "Message queues (e.g., RabbitMQ)",
            "Distributed systems basics",
            "CI/CD pipelines",
            "Code reviews & standards",
            "Team leadership"
        },
        new[] { "Design systems (e.g., order system)", "Handle failures/retries", "Trade-offs discussion", "Architecture decisions" });

    public static readonly TrackInfo Architect = new(
        Track.Architect, "architect", "🔴", "Architect / Principal", "10+ years",
        "Big Picture + Platform Thinking",
        new[]
        {
            "Distributed system design",
            "Multi-tenant SaaS architecture",
            "Cloud architecture (Azure/AWS)",
            "Security, compliance",
            "Performance at scale",
            "Cost optimization",
            "Domain-driven design (DDD)"
        },
        new[] { "End-to-end architecture", "Scalability strategy", "Data flow + infra design", "Trade-offs at scale" });

    public static readonly IReadOnlyList<TrackInfo> All = new[]
    {
        Beginner, Junior, MidSenior, SeniorLead, Architect
    };

    public static TrackInfo? FindBySlug(string slug) =>
        All.FirstOrDefault(t => t.Slug.Equals(slug, StringComparison.OrdinalIgnoreCase));

    public static bool Matches(Kata k, Track t) => t switch
    {
        Track.Beginner => k.Difficulty == Difficulty.Junior,

        Track.Junior =>
            k.Difficulty == Difficulty.Junior
            || (k.Difficulty == Difficulty.Mid
                && (k.Topic == Topic.WebApi || k.Topic == Topic.Data
                    || HasAnyTag(k, "async", "await", "dependency-injection", "ef-core", "linq"))),

        Track.MidSenior =>
            k.Difficulty == Difficulty.Mid
            || (k.Difficulty == Difficulty.Senior
                && k.Topic != Topic.Data),

        Track.SeniorLead =>
            k.Difficulty == Difficulty.Senior,

        Track.Architect =>
            k.Topic == Topic.Architecture
            || (k.Difficulty == Difficulty.Senior
                && (k.Topic == Topic.Data
                    || HasAnyTag(k, "distributed", "multi-tenant", "architecture", "scalability"))),

        _ => false
    };

    private static bool HasAnyTag(Kata k, params string[] needles)
    {
        foreach (var tag in k.Tags)
            foreach (var needle in needles)
                if (tag.Contains(needle, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
