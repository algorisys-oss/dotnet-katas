using Katas.Core.Models;

namespace Katas.Core.Abstractions;

public interface IKataRunner
{
    IAsyncEnumerable<string> StreamAsync(
        Kata kata,
        CancellationToken cancellationToken = default);

    Task<RunResult> RunAsync(
        Kata kata,
        CancellationToken cancellationToken = default);
}
