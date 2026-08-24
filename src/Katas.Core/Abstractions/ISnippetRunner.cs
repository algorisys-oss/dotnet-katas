using Katas.Core.Models;

namespace Katas.Core.Abstractions;

/// <summary>
/// Compiles and runs a standalone C# snippet out of process. Implementations execute
/// arbitrary code, so a host must only register one when it has decided that is acceptable.
/// </summary>
public interface ISnippetRunner
{
    /// <summary>False when execution is disabled by configuration; the UI hides the panel.</summary>
    bool Enabled { get; }

    /// <summary>Why execution is disabled, for display. Null when <see cref="Enabled"/> is true.</summary>
    string? DisabledReason { get; }

    IAsyncEnumerable<string> StreamAsync(string code, CancellationToken cancellationToken = default);
}
