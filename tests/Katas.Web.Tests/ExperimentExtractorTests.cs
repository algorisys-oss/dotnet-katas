using Katas.Core.Services;
using Xunit;

namespace Katas.Web.Tests;

public class ExperimentExtractorTests
{
    [Fact]
    public void Extracts_the_csharp_fence_under_the_experiment_heading()
    {
        var body = """
            ## Concept
            ```csharp
            // not this one
            ```

            ## Experiment

            ```csharp
            Console.WriteLine("hi");
            ```

            ## Expected Output

            ```
            hi
            ```
            """;

        Assert.Equal("Console.WriteLine(\"hi\");", ExperimentExtractor.Extract(body));
    }

    [Fact]
    public void Joins_multiple_csharp_fences_in_the_same_section()
    {
        var body = """
            ## Experiment

            ```csharp
            var a = 1;
            ```

            Then:

            ```csharp
            var b = 2;
            ```

            ## Expected Output
            """;

        Assert.Equal("var a = 1;\n\nvar b = 2;", ExperimentExtractor.Extract(body));
    }

    [Fact]
    public void Skips_non_csharp_fences()
    {
        var body = """
            ## Experiment

            ```bash
            dotnet run
            ```

            ```csharp
            var a = 1;
            ```

            ## Expected Output
            """;

        Assert.Equal("var a = 1;", ExperimentExtractor.Extract(body));
    }

    [Fact]
    public void Stops_at_the_next_section_but_not_at_a_heading_inside_a_fence()
    {
        var body = """
            ## Experiment

            ```csharp
            Console.WriteLine("## Expected Output");
            ```

            ## Expected Output

            ```csharp
            // must not be picked up
            ```
            """;

        Assert.Equal("Console.WriteLine(\"## Expected Output\");", ExperimentExtractor.Extract(body));
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("## Concept\nno experiment here")]
    [InlineData("## Experiment\n\nprose only, no fence\n\n## Expected Output")]
    public void Returns_null_when_there_is_no_csharp_experiment(string? body)
    {
        Assert.Null(ExperimentExtractor.Extract(body));
    }
}
