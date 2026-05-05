namespace Katas.Core.Models;

public sealed record KataFilter(
    Topic? Topic = null,
    Difficulty? Difficulty = null,
    string? Company = null,
    string? Tag = null,
    string? Search = null,
    Track? Track = null);
