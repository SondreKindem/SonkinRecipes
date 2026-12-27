using Markdig;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Microsoft.AspNetCore.Components;
using SonkinRecipes.Core;

namespace SonkinRecipes.UI;

/// <summary>Turns the Markdown in a recipe into HTML. The text may come from any website, so it is not trusted.</summary>
public static class MarkdownText
{
    static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .DisableHtml()
        .UseSoftlineBreakAsHardlineBreak()
        .UseAutoLinks()
        .Build();

    public static MarkupString ToHtml(string? text)
    {
        var document = Markdown.Parse(text ?? "", Pipeline);
        foreach (var link in document.Descendants<LinkInline>())
        {
            // A picture from elsewhere would tell that site who is reading, so show a link to it instead.
            link.IsImage = false;
            if (!RecipeRules.IsWebAddress(link.Url)) link.Url = "";
            OpenElsewhere(link);
        }
        foreach (var link in document.Descendants<AutolinkInline>())
        {
            if (!link.IsEmail && !RecipeRules.IsWebAddress(link.Url)) link.Url = "";
            OpenElsewhere(link);
        }
        return new MarkupString(document.ToHtml(Pipeline));
    }

    static void OpenElsewhere(MarkdownObject link)
    {
        var attributes = link.GetAttributes();
        attributes.AddPropertyIfNotExist("target", "_blank");
        attributes.AddPropertyIfNotExist("rel", "noopener noreferrer");
    }
}
