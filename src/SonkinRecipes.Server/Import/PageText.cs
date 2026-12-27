using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;

namespace SonkinRecipes.Server.Import;

/// <summary>The text of a page the way a reader sees it, with a line for each block.</summary>
public static partial class PageText
{
    static readonly HashSet<string> Hidden = new(StringComparer.OrdinalIgnoreCase)
        { "script", "style", "noscript", "template", "svg", "button", "select", "input", "textarea", "iframe", "head" };

    static readonly HashSet<string> Around = new(StringComparer.OrdinalIgnoreCase) { "nav", "header", "footer", "aside", "form" };

    static readonly HashSet<string> Inline = new(StringComparer.OrdinalIgnoreCase)
        { "a", "abbr", "b", "bdi", "cite", "code", "data", "del", "em", "font", "i", "ins", "kbd", "label", "mark", "q", "s", "small", "span", "strong", "sub", "sup", "time", "u", "var" };

    [GeneratedRegex(@"[^\S\n]+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@" ?\n[ \n]*")]
    private static partial Regex Breaks();

    /// <summary>Text with line breaks. Menus, footers and the like are left out unless asked for by name.</summary>
    public static string Of(IElement element)
    {
        var text = new StringBuilder();
        Write(element, text, top: true);
        return Breaks().Replace(Spaces().Replace(text.ToString(), " "), "\n").Trim();
    }

    public static string OneLine(IElement element) => Of(element).Replace('\n', ' ');

    public static bool IsHidden(IElement e) => Hidden.Contains(e.LocalName) || e.HasAttribute("hidden") || e.GetAttribute("aria-hidden") == "true";

    public static bool IsAround(IElement e) => Around.Contains(e.LocalName);

    static void Write(INode node, StringBuilder text, bool top = false)
    {
        switch (node)
        {
            case IText t:
                text.Append(t.Data.Replace('\n', ' ').Replace('\r', ' '));
                break;
            case IElement { LocalName: "br" }:
                text.Append('\n');
                break;
            case IElement e when top || (!IsHidden(e) && !IsAround(e)):
                var block = !Inline.Contains(e.LocalName);
                if (block) text.Append('\n');
                foreach (var child in e.ChildNodes) Write(child, text);
                if (block) text.Append('\n');
                break;
        }
    }
}
