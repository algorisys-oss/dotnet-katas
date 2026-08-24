using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Katas.Core.Abstractions;

namespace Katas.Runner;

public sealed class SnippetRunnerOptions
{
    /// <summary>Must be set deliberately by the host. This class executes arbitrary C#.</summary>
    public bool Enabled { get; set; }

    public string? DisabledReason { get; set; }

    /// <summary>Generous by default: some katas deliberately stall for ~20 seconds.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(90);

    /// <summary>One pre-restored scratch project is leased per concurrent run.</summary>
    public int MaxConcurrent { get; set; } = 2;

    public int MaxCodeLength { get; set; } = 64 * 1024;

    /// <summary>Where the scratch projects live. Defaults to a temp directory.</summary>
    public string? ScratchRoot { get; set; }
}

/// <summary>
/// Compiles and runs a snippet as a standalone top-level program in a child process.
/// <para>
/// Out of process on purpose: several katas deliberately deadlock, spin forever, or would
/// terminate the host, and a child process contains all three. The child is killed with its
/// whole tree on timeout or cancellation.
/// </para>
/// </summary>
public sealed class SnippetRunner : ISnippetRunner, IDisposable
{
    private const string ProjectFile = """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <OutputType>Exe</OutputType>
            <TargetFramework>net9.0</TargetFramework>
            <ImplicitUsings>enable</ImplicitUsings>
            <Nullable>enable</Nullable>
            <LangVersion>latest</LangVersion>
            <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
            <NoWarn>CS0168;CS0219;CS1998;CS8321;CS0162</NoWarn>
            <ServerGarbageCollection>false</ServerGarbageCollection>
          </PropertyGroup>
          <ItemGroup>
            <Compile Include="Program.cs" />
            <PackageReference Include="System.Threading.RateLimiting" Version="9.0.0" />
          </ItemGroup>
        </Project>
        """;

    private readonly SnippetRunnerOptions _options;
    private readonly string _root;
    private readonly Channel<int> _slots;
    private readonly SemaphoreSlim _initGate = new(1, 1);

    public SnippetRunner(SnippetRunnerOptions? options = null)
    {
        _options = options ?? new SnippetRunnerOptions();
        _root = _options.ScratchRoot
                ?? Path.Combine(Path.GetTempPath(), "dotnet-katas-snippets");

        var count = Math.Max(1, _options.MaxConcurrent);
        _slots = Channel.CreateBounded<int>(count);
        for (var i = 0; i < count; i++) _slots.Writer.TryWrite(i);
    }

    public bool Enabled => _options.Enabled;

    public string? DisabledReason => _options.Enabled ? null : _options.DisabledReason;

    public async IAsyncEnumerable<string> StreamAsync(
        string code,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled)
        {
            yield return $"[runner] execution is disabled. {_options.DisabledReason}";
            yield break;
        }

        if (string.IsNullOrWhiteSpace(code))
        {
            yield return "[runner] nothing to run.";
            yield break;
        }

        if (code.Length > _options.MaxCodeLength)
        {
            yield return $"[runner] snippet is {code.Length} chars; the limit is {_options.MaxCodeLength}.";
            yield break;
        }

        var slot = await _slots.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var dir = Path.Combine(_root, $"slot-{slot}");
            await EnsureRestoredAsync(dir, cancellationToken).ConfigureAwait(false);
            await File.WriteAllTextAsync(Path.Combine(dir, "Program.cs"), code, cancellationToken)
                      .ConfigureAwait(false);

            yield return $"[runner] building in {dir}";
            await foreach (var line in RunDotnetAsync(
                dir, ["build", "-c", "Release", "-v", "q", "--nologo", "--no-restore"],
                cancellationToken).ConfigureAwait(false))
            {
                yield return line;
                if (line.StartsWith("[runner] exit=", StringComparison.Ordinal)
                    && line != "[runner] exit=0")
                {
                    yield return "[runner] build failed. Not running.";
                    yield break;
                }
            }

            yield return "[runner] running";
            await foreach (var line in RunDotnetAsync(
                dir, ["run", "-c", "Release", "--no-build", "--no-restore"],
                cancellationToken).ConfigureAwait(false))
            {
                yield return line;
            }
        }
        finally
        {
            _slots.Writer.TryWrite(slot);
        }
    }

    private async Task EnsureRestoredAsync(string dir, CancellationToken cancellationToken)
    {
        if (File.Exists(Path.Combine(dir, "obj", "project.assets.json"))) return;

        await _initGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Directory.CreateDirectory(dir);
            var csproj = Path.Combine(dir, "snippet.csproj");
            if (!File.Exists(csproj))
                await File.WriteAllTextAsync(csproj, ProjectFile, cancellationToken).ConfigureAwait(false);
            if (!File.Exists(Path.Combine(dir, "Program.cs")))
                await File.WriteAllTextAsync(Path.Combine(dir, "Program.cs"), "// placeholder\n",
                    cancellationToken).ConfigureAwait(false);

            if (!File.Exists(Path.Combine(dir, "obj", "project.assets.json")))
            {
                await foreach (var _ in RunDotnetAsync(dir, ["restore", "-v", "q", "--nologo"],
                                   cancellationToken).ConfigureAwait(false)) { }
            }
        }
        finally
        {
            _initGate.Release();
        }
    }

    private async IAsyncEnumerable<string> RunDotnetAsync(
        string workingDirectory,
        string[] args,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "dotnet",
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        psi.Environment["DOTNET_NOLOGO"] = "1";

        var channel = Channel.CreateUnbounded<string>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false
        });

        using var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        proc.OutputDataReceived += (_, e) => { if (e.Data is not null) channel.Writer.TryWrite(e.Data); };
        proc.ErrorDataReceived += (_, e) => { if (e.Data is not null) channel.Writer.TryWrite(e.Data); };
        proc.Exited += (_, _) => channel.Writer.TryComplete();

        proc.Start();
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(_options.Timeout);

        // A yield cannot sit inside a try/catch, so cancellation is caught around each
        // await and turned into a flag. The try/finally (legal around a yield) guarantees
        // the child is killed even when the consumer abandons the iterator part-way,
        // which is what happens when a browser navigates away mid-run.
        var timedOut = false;
        var stopped = false;

        try
        {
            while (true)
            {
                bool more;
                try
                {
                    more = await channel.Reader.WaitToReadAsync(timeoutCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    stopped = cancellationToken.IsCancellationRequested;
                    timedOut = !stopped;
                    break;
                }

                if (!more) break;
                while (channel.Reader.TryRead(out var line)) yield return line;
            }

            if (!timedOut && !stopped)
            {
                try
                {
                    await proc.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    stopped = cancellationToken.IsCancellationRequested;
                    timedOut = !stopped;
                }
            }
        }
        finally
        {
            if (!proc.HasExited)
            {
                try { proc.Kill(entireProcessTree: true); } catch { /* already gone */ }
                try { proc.WaitForExit(5_000); } catch { /* best effort */ }
            }
        }

        // Drain anything the process emitted before it was killed.
        while (channel.Reader.TryRead(out var tail)) yield return tail;

        if (timedOut)
        {
            yield return $"[runner] TIMED OUT after {_options.Timeout.TotalSeconds:F0}s, process tree killed.";
            yield return "[runner] exit=-1";
        }
        else if (stopped)
        {
            yield return "[runner] stopped, process tree killed.";
            yield return "[runner] exit=-1";
        }
        else
        {
            yield return $"[runner] exit={proc.ExitCode}";
        }
    }

    public void Dispose() => _initGate.Dispose();
}
