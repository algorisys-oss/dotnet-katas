namespace Katas.Core.Models;

public sealed record LearnPhase
{
    public required int Number { get; init; }
    public required string Slug { get; init; }
    public required string Title { get; init; }
    public string Summary { get; init; } = "";
    public required IReadOnlyList<LearnKata> Katas { get; init; }

    public string Label => $"{Number:00} · {Title}";
    public int TotalMinutes => Katas.Sum(k => k.EstimatedMinutes);
}
