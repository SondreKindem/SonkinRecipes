using SonkinRecipes.UI;

namespace SonkinRecipes.Tests;

public class MarkdownTextTests
{
    [Theory]
    [InlineData("<script>alert(1)</script>", "<script")]
    [InlineData("[x](javascript:alert(1))", "href=\"javascript")]
    [InlineData("[x]( JaVaScRiPt:alert(1))", "script:")]
    [InlineData("<javascript:alert(1)>", "href=\"javascript")]
    [InlineData("[x](data:text/html,hi)", "data:")]
    [InlineData("[x][1]\n\n[1]: javascript:alert(1)", "href=\"javascript")]
    [InlineData("![x](https://tracker.example/p.png)", "<img")]
    public void Unsafe_content_does_not_get_through(string text, string forbidden)
    {
        Assert.DoesNotContain(forbidden, MarkdownText.ToHtml(text).Value, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Ordinary_text_keeps_its_line_breaks_and_links()
    {
        var html = MarkdownText.ToHtml("One\nTwo **bold** https://example.com").Value;
        Assert.Contains("One<br />", html);
        Assert.Contains("<strong>bold</strong>", html);
        Assert.Contains("href=\"https://example.com\"", html);
        Assert.Contains("rel=\"noopener noreferrer\"", html);
    }
}
