using System.Text;
using Katas.Core.Models;

namespace Katas.Core.Services;

/// <summary>
/// Splits a kata body into prose blocks and interactive-visualizer placeholders.
/// A visualizer is a single line: <c>:::visual thread-pool</c>, optionally followed by a
/// caption after a pipe: <c>:::visual thread-pool | Four workers, twelve queued items</c>.
/// Directives inside fenced code blocks are left alone so a kata can document the syntax.
/// </summary>
public static class KataBodyParser
{
    private const string Directive = ":::visual";

    public static IReadOnlyList<KataSegment> Parse(string body)
    {
        var segments = new List<KataSegment>();
        var prose = new StringBuilder();
        var inFence = false;
        string? fenceMarker = null;

        foreach (var rawLine in (body ?? "").Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            var trimmed = line.TrimStart();

            if (IsFence(trimmed, out var marker))
            {
                if (!inFence)
                {
                    inFence = true;
                    fenceMarker = marker;
                }
                else if (marker.StartsWith(fenceMarker!, StringComparison.Ordinal))
                {
                    inFence = false;
                    fenceMarker = null;
                }

                prose.Append(line).Append('\n');
                continue;
            }

            if (!inFence && trimmed.StartsWith(Directive, StringComparison.Ordinal))
            {
                var arg = trimmed[Directive.Length..].Trim();
                if (arg.Length > 0)
                {
                    Flush(segments, prose);

                    var pipe = arg.IndexOf('|');
                    var key = (pipe < 0 ? arg : arg[..pipe]).Trim();
                    var caption = pipe < 0 ? null : arg[(pipe + 1)..].Trim();

                    if (key.Length > 0)
                    {
                        segments.Add(new KataSegment.Visual(
                            key,
                            string.IsNullOrWhiteSpace(caption) ? null : caption));
                        continue;
                    }
                }
            }

            prose.Append(line).Append('\n');
        }

        Flush(segments, prose);
        return segments;
    }

    private static bool IsFence(string trimmed, out string marker)
    {
        marker = "";
        if (trimmed.StartsWith("```", StringComparison.Ordinal)) marker = "```";
        else if (trimmed.StartsWith("~~~", StringComparison.Ordinal)) marker = "~~~";
        return marker.Length > 0;
    }

    private static void Flush(List<KataSegment> segments, StringBuilder prose)
    {
        var text = prose.ToString();
        prose.Clear();
        if (!string.IsNullOrWhiteSpace(text))
            segments.Add(new KataSegment.Prose(text.Trim('\n')));
    }
}
