namespace Katas.Core.Models;

/// <summary>
/// A kata body is a sequence of prose blocks interleaved with interactive visualizers.
/// The markdown carries the visualizers as one-line <c>:::visual &lt;key&gt;</c> directives.
/// </summary>
public abstract record KataSegment
{
    public sealed record Prose(string Markdown) : KataSegment;

    public sealed record Visual(string Key, string? Caption) : KataSegment;
}
