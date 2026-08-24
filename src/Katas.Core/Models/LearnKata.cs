namespace Katas.Core.Models;

public sealed record LearnKata
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required int Phase { get; init; }
    public required int Sequence { get; init; }
    public required LearnDifficulty Difficulty { get; init; }
    public IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Prerequisites { get; init; } = Array.Empty<string>();
    public int EstimatedMinutes { get; init; }

    public required string FilePath { get; init; }
    public required string MarkdownBody { get; init; }
    public required IReadOnlyList<KataSegment> Segments { get; init; }

    /// <summary>
    /// The C# from the kata's <c>## Experiment</c> section, ready to compile as a
    /// standalone top-level program. Null when the kata has no C# experiment.
    /// </summary>
    public string? ExperimentCode { get; init; }

    /// <summary>Visualizer keys referenced by the body, in document order.</summary>
    public IReadOnlyList<string> Visuals => Segments
        .OfType<KataSegment.Visual>()
        .Select(v => v.Key)
        .ToList();
}
