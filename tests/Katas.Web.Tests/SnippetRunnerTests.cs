using Katas.Runner;
using Xunit;

namespace Katas.Web.Tests;

public class SnippetRunnerTests
{
    private static SnippetRunnerOptions Sandbox(TimeSpan? timeout = null) => new()
    {
        Enabled = true,
        MaxConcurrent = 1,
        Timeout = timeout ?? TimeSpan.FromMinutes(2),
        ScratchRoot = Path.Combine(Path.GetTempPath(), "katas-snippet-tests-" + Guid.NewGuid().ToString("N"))
    };

    private static async Task<List<string>> Collect(SnippetRunner runner, string code,
                                                    CancellationToken ct = default)
    {
        var lines = new List<string>();
        await foreach (var line in runner.StreamAsync(code, ct)) lines.Add(line);
        return lines;
    }

    [Fact]
    public void Is_disabled_unless_the_host_opts_in()
    {
        using var runner = new SnippetRunner();
        Assert.False(runner.Enabled);
    }

    [Fact]
    public async Task Refuses_to_run_when_disabled()
    {
        using var runner = new SnippetRunner(new SnippetRunnerOptions
        {
            Enabled = false,
            DisabledReason = "not here."
        });

        var lines = await Collect(runner, "Console.WriteLine(1);");

        Assert.Contains(lines, l => l.Contains("execution is disabled", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(lines, l => l == "[runner] running");
    }

    [Fact]
    public async Task Refuses_an_oversized_snippet()
    {
        var options = Sandbox();
        options.MaxCodeLength = 10;
        using var runner = new SnippetRunner(options);

        Assert.Contains(await Collect(runner, new string('x', 50)),
            l => l.Contains("the limit is 10", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Refuses_an_empty_snippet()
    {
        using var runner = new SnippetRunner(Sandbox());

        Assert.Contains(await Collect(runner, "   "), l => l.Contains("nothing to run"));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Runs_a_snippet_and_streams_its_output()
    {
        using var runner = new SnippetRunner(Sandbox());

        var lines = await Collect(runner,
            "Console.WriteLine(\"hello from the runner\");\nConsole.WriteLine(40 + 2);");

        Assert.Contains(lines, l => l == "hello from the runner");
        Assert.Contains(lines, l => l == "42");
        Assert.Equal("[runner] exit=0", lines[^1]);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Reports_a_compile_error_and_does_not_run()
    {
        using var runner = new SnippetRunner(Sandbox());

        var lines = await Collect(runner, "this is not valid C#;");

        Assert.Contains(lines, l => l.Contains(": error CS", StringComparison.Ordinal));
        Assert.Contains(lines, l => l.Contains("build failed", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, l => l == "[runner] running");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Times_out_a_runaway_snippet_instead_of_throwing()
    {
        using var runner = new SnippetRunner(Sandbox(TimeSpan.FromSeconds(8)));

        // Several katas deliberately hang. The timeout must surface as ordinary output,
        // not as an OperationCanceledException escaping the iterator.
        var lines = await Collect(runner, "Console.WriteLine(\"hanging\");\nwhile (true) { }");

        Assert.Contains(lines, l => l == "hanging");
        Assert.Contains(lines, l => l.Contains("TIMED OUT", StringComparison.Ordinal));
        Assert.Equal("[runner] exit=-1", lines[^1]);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Kills_the_child_when_the_consumer_abandons_the_iterator()
    {
        using var runner = new SnippetRunner(Sandbox());
        var before = System.Diagnostics.Process.GetProcessesByName("dotnet").Length;

        // A browser navigating away mid-run abandons the enumerator without cancelling.
        await foreach (var line in runner.StreamAsync(
                           "Console.WriteLine(\"started\");\nwhile (true) { }"))
        {
            if (line == "started") break;
        }

        await Task.Delay(2000);

        var after = System.Diagnostics.Process.GetProcessesByName("dotnet").Length;
        Assert.True(after <= before,
            $"orphaned {after - before} dotnet process(es); the child must be killed on disposal");
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Stops_cleanly_when_the_caller_cancels()
    {
        using var runner = new SnippetRunner(Sandbox());
        using var cts = new CancellationTokenSource();
        var lines = new List<string>();

        await foreach (var line in runner.StreamAsync(
                           "Console.WriteLine(\"started\");\nwhile (true) { }", cts.Token))
        {
            lines.Add(line);
            if (line == "started") cts.CancelAfter(TimeSpan.FromMilliseconds(300));
        }

        Assert.Contains(lines, l => l == "started");
        Assert.Contains(lines, l => l.Contains("stopped", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("[runner] exit=-1", lines[^1]);
    }
}
