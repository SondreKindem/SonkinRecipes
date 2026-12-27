using SonkinRecipes.Core;
using SonkinRecipes.Server.Import;

namespace SonkinRecipes.Tests;

public class CopiedTextTests
{
    [Theory]
    [InlineData("**Ingredienser**", "Ingredienser")]
    [InlineData("- $\\frac{1}{2}$ ts salt", "- 1/2 ts salt")]
    [InlineData("> A *good* soup &amp; bread", "A good soup & bread")]
    [InlineData("<table><tr><td>2 dl</td><td>milk</td></tr><tr><td>1</td><td>egg</td></tr></table>", "2 dl milk\n1 egg")]
    [InlineData("| Amount | Food |\n| --- | --- |\n| 2 dl | milk |", "Amount Food\n2 dl milk")]
    [InlineData("![image](1,2,3,4)\n# Soup\n\n- 1 onion", "# Soup\n- 1 onion")]
    [InlineData("2 eggs\n---\n1 * 2", "2 eggs\n1 * 2")]
    public void Markup_is_taken_away(string markdown, string text) => Assert.Equal(text, CopiedText.Clean(markdown));

    [Fact]
    public void A_model_that_repeats_itself_is_cut_short() =>
        Assert.Equal(3, CopiedText.Clean(string.Join('\n', Enumerable.Repeat("1 ts salt", 200))).Split('\n').Length);

    [Fact]
    public void Norwegian_letters_come_back() =>
        Assert.Equal("2 gulrøtter og 1 vårløk\n1 pitabrød med smør\n1 ss olje og ½ sitron", NorwegianLetters.RestoreText("2 gulrotter og 1 vårlok\n1 pitabrod med smor\n1 ss olje og ½ citron"));
}
