namespace Katas.Core.Models;

public sealed record Kata
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required Topic Topic { get; init; }
    public string? Subtopic { get; init; }
    public required Difficulty Difficulty { get; init; }
    public IReadOnlyList<string> Companies { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();
    public int EstimatedMinutes { get; init; }

    public required string FolderPath { get; init; }
    public required string ReadmePath { get; init; }
    public string? TestsProjectPath { get; init; }

    public required string MarkdownBody { get; init; }
}
