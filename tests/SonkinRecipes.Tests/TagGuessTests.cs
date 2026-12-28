using SonkinRecipes.UI;

namespace SonkinRecipes.Tests;

public class TagGuessTests
{
    static string Guess(string title, string ingredients = "", string steps = "", string about = "", params string[] known) =>
        string.Join(", ", TagGuess.Read(new(title, about, ingredients, steps), known));

    [Theory]
    [InlineData("Kremet gryte", "kyllingfilet\nfløte", "Stekes i airfryer.", "Chicken, Air fryer")]
    [InlineData("Creamy stew", "chicken thighs\ncream", "Leave it in the slow cooker for 6 hours.", "Chicken, Slow cooker")]
    [InlineData("Lasagne", "kjøttdeig\nmelk", "Sett den i ovnen.", "Beef, Italian, Oven")]
    [InlineData("Fårikål", "fårekjøtt\nkål", "Kok den.", "Lamb, Norwegian")]
    [InlineData("Taco", "viltkjøttdeig", "", "Game, Mexican")]
    [InlineData("Dagens", "laks\nreker", "", "Fish, Seafood")]
    public void The_meat_the_equipment_and_the_country_are_read_in_Norwegian_and_English(string title, string ingredients, string steps, string tags) =>
        Assert.Equal(tags, Guess(title, ingredients, steps));

    [Theory]
    [InlineData("Soup", "chicken stock\nfish sauce\nbeef tomatoes")]
    [InlineData("Suppe", "kyllingbuljong\nfiskesaus\nbifftomater\noksekraft\nlakserogn\nkylling- eller grønnsakskraft")]
    [InlineData("Gryte", "vegansk kylling\nplant-based beef\ngreek yoghurt\nfrench fries")]
    [InlineData("Bread and butter pudding", "lambrusco\nseig karamell")]
    public void A_flavour_or_an_imitation_is_not_taken_for_the_meat(string title, string ingredients) =>
        Assert.Equal("", Guess(title, ingredients));

    [Fact]
    public void A_recipe_that_is_only_a_description_is_read_too() =>
        Assert.Equal("Pork, Pressure cooker, Korean", Guess("Søndag", about: "Koreansk svinenakke i trykkoker."));

    [Fact]
    public void The_names_the_household_already_uses_are_kept() =>
        Assert.Equal("kylling, Crockpot", Guess("Gryte", "chicken", "Use a slow cooker.", known: ["Middag", "kylling", "Crockpot"]));

    [Fact]
    public void A_tag_in_the_other_language_says_the_same()
    {
        Assert.True(TagGuess.IsSaid("Chicken", ["Middag", "kylling"]));
        Assert.False(TagGuess.IsSaid("Chicken", ["Middag", "Vilt"]));
        Assert.False(TagGuess.IsSaid("Something else", ["Something else"]));
    }
}
