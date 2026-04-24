using Markdig;

namespace Katas.Core.Services;

public sealed class MarkdownRenderer
{
    private readonly MarkdownPipeline _pipeline;

    public MarkdownRenderer()
    {
        _pipeline = new MarkdownPipelineBuilder()
            .UseAdvancedExtensions()
            .UseAutoLinks()
            .UsePipeTables()
            .UseEmphasisExtras()
            .Build();
    }

    public string ToHtml(string markdown) => Markdown.ToHtml(markdown ?? "", _pipeline);
}
