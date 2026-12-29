using SonkinRecipes.Core;

namespace SonkinRecipes.Tests;

public class RecipeLanguageTests
{
    [Theory]
    [InlineData("Stekt and", "Skjær løken og stek den.", "nb")]
    [InlineData("Köttbullar", "Blanda färs och lök. Stek till de är klara.", "sv")]
    [InlineData("Stew", "Chop the onions and fry them until soft.", "en")]
    [InlineData("Pizza", null, null)]
    [InlineData("Stekt and", null, null)]
    public void Guesses_the_language(string title, string? description, string? language) =>
        Assert.Equal(language, RecipeLanguage.Of(new() { Title = title, Description = description }));

    [Theory]
    [InlineData("de-DE", "de-DE")]
    [InlineData("Norwegian Bokmål", "en")]
    public void Trusts_what_the_recipe_says_when_it_is_a_language_code(string said, string language) =>
        Assert.Equal(language, RecipeLanguage.Of(new() { Title = "Soup", Description = "Peel and boil the potatoes.", Language = said }));
}
