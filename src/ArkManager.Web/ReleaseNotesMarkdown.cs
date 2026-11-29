using System.Globalization;
using Markdig;
using Markdig.Renderers;

namespace ArkManager.Web;

internal static class ReleaseNotesMarkdown
{
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .DisableHtml().UsePipeTables().UseTaskLists().UseEmphasisExtras().Build();

    public static string Render(string markdown, Uri releasePage)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        var renderer = new HtmlRenderer(writer)
        {
            LinkRewriter = url => Uri.TryCreate(releasePage, url, out var destination) &&
                destination.Scheme == Uri.UriSchemeHttps && destination.UserInfo.Length == 0
                    ? destination.AbsoluteUri : "#"
        };
        Pipeline.Setup(renderer);
        renderer.Render(Markdown.Parse(markdown, Pipeline));
        return writer.ToString();
    }
}
