using System.Text;

namespace Katas.Core.Services;

/// <summary>
/// Pulls the C# out of a kata's <c>## Experiment</c> section. The result is a complete
/// top-level program — the same text a reader would paste into <c>dotnet new console</c>.
/// </summary>
public static class ExperimentExtractor
{
    private const string Heading = "## Experiment";

    public static string? Extract(string? body)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;

        var lines = body.Split('\n');
        var i = Array.FindIndex(lines, l => l.TrimEnd('\r').Trim() == Heading);
        if (i < 0) return null;

        var code = new StringBuilder();
        var inFence = false;

        for (i++; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd('\r');
            var trimmed = line.Trim();

            // Stop at the next section, but only outside a fence — a fence may contain '## '.
            if (!inFence && trimmed.StartsWith("## ", StringComparison.Ordinal)) break;

            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                if (!inFence)
                {
                    // Only collect C# fences; skip output/text blocks.
                    var lang = trimmed[3..].Trim();
                    inFence = lang is "csharp" or "cs" or "c#";
                    if (inFence)
                    {
                        // Separate consecutive fences so the joined program stays readable.
                        if (code.Length > 0) code.Append('\n');
                        continue;
                    }

                    // Skip a non-C# fence wholesale.
                    for (i++; i < lines.Length; i++)
                        if (lines[i].TrimEnd('\r').Trim().StartsWith("```", StringComparison.Ordinal)) break;
                    continue;
                }

                inFence = false;
                continue;
            }

            if (inFence) code.Append(line).Append('\n');
        }

        var text = code.ToString().Trim('\n');
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }
}
