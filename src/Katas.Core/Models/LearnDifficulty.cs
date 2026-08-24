namespace Katas.Core.Models;

public enum LearnDifficulty
{
    Beginner,
    Intermediate,
    Advanced
}

public static class LearnDifficultyExtensions
{
    public static string ToSlug(this LearnDifficulty d) => d switch
    {
        LearnDifficulty.Beginner => "beginner",
        LearnDifficulty.Intermediate => "intermediate",
        LearnDifficulty.Advanced => "advanced",
        _ => throw new ArgumentOutOfRangeException(nameof(d))
    };

    public static string DisplayName(this LearnDifficulty d) => d switch
    {
        LearnDifficulty.Beginner => "Beginner",
        LearnDifficulty.Intermediate => "Intermediate",
        LearnDifficulty.Advanced => "Advanced",
        _ => throw new ArgumentOutOfRangeException(nameof(d))
    };
}
