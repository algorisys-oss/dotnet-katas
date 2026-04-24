using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Katas.Core.Abstractions;
using Katas.Core.Models;

namespace Katas.Runner;

public sealed class DotnetTestRunnerOptions
{
    public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(2);
    public int MaxConcurrent { get; set; } = Math.Max(1, Environment.ProcessorCount / 2);
}

public sealed class DotnetTestRunner : IKataRunner
{
    private readonly DotnetTestRunnerOptions _options;
    private readonly SemaphoreSlim _gate;

    public DotnetTestRunner(DotnetTestRunnerOptions? options = null)
    {
        _options = options ?? new DotnetTestRunnerOptions();
        _gate = new SemaphoreSlim(_options.MaxConcurrent, _options.MaxConcurrent);
    }

    public async IAsyncEnumerable<string> StreamAsync(
        Kata kata,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(kata.TestsProjectPath))
        {
            yield return $"[runner] no Tests/*.csproj found under {kata.FolderPath}";
            yield break;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        Process? proc = null;
        var channel = Channel.CreateUnbounded<string>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false
        });

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "dotnet",
                WorkingDirectory = Path.GetDirectoryName(kata.TestsProjectPath)!,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("test");
            psi.ArgumentList.Add("--nologo");
            psi.ArgumentList.Add("--logger:console;verbosity=normal");
            psi.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
            psi.Environment["DOTNET_NOLOGO"] = "1";

            proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
            proc.OutputDataReceived += (_, e) =>
            {
                if (e.Data is not null) channel.Writer.TryWrite(e.Data);
            };
            proc.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is not null) channel.Writer.TryWrite(e.Data);
            };
            proc.Exited += (_, _) => channel.Writer.TryComplete();

            proc.Start();
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(_options.Timeout);

            yield return $"[runner] dotnet test in {psi.WorkingDirectory}";
            yield return $"[runner] pid={proc.Id} timeout={_options.Timeout}";

            while (await channel.Reader.WaitToReadAsync(timeoutCts.Token).ConfigureAwait(false))
            {
                while (channel.Reader.TryRead(out var line))
                    yield return line;
            }

            await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
            yield return $"[runner] exit={proc.ExitCode}";
        }
        finally
        {
            try
            {
                if (proc is { HasExited: false })
                {
                    proc.Kill(entireProcessTree: true);
                }
            }
            catch { /* swallow — process may already be gone */ }
            proc?.Dispose();
            _gate.Release();
        }
    }

    public async Task<RunResult> RunAsync(Kata kata, CancellationToken cancellationToken = default)
    {
        var stdout = new System.Text.StringBuilder();
        var sw = Stopwatch.StartNew();
        var timedOut = false;
        var exitCode = -1;

        try
        {
            await foreach (var line in StreamAsync(kata, cancellationToken).ConfigureAwait(false))
            {
                stdout.AppendLine(line);
                if (line.StartsWith("[runner] exit=", StringComparison.Ordinal)
                    && int.TryParse(line.AsSpan("[runner] exit=".Length), out var code))
                {
                    exitCode = code;
                }
            }
        }
        catch (OperationCanceledException)
        {
            timedOut = !cancellationToken.IsCancellationRequested;
        }

        sw.Stop();
        return new RunResult(
            Success: exitCode == 0,
            ExitCode: exitCode,
            Duration: sw.Elapsed,
            Stdout: stdout.ToString(),
            Stderr: string.Empty,
            TimedOut: timedOut);
    }
}
