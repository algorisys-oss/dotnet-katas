namespace Katas.Core.Models;

public sealed record RunResult(
    bool Success,
    int ExitCode,
    TimeSpan Duration,
    string Stdout,
    string Stderr,
    bool TimedOut);
