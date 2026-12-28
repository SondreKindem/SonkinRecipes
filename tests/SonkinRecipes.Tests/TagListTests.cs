using SonkinRecipes.Core;
using SonkinRecipes.UI;

namespace SonkinRecipes.Tests;

public class TagListTests
{
    static RecipeSummary With(params string[] tags) => new("id", "Title", null, null, null, null, [.. tags], false);

    [Fact]
    public void Tags_are_counted_whatever_their_capital_letters_with_the_most_used_first()
    {
        var tags = TagList.Count([With("Chicken", "Italian"), With("chicken"), With("Chicken", "Air fryer")]);
        Assert.Equal([("Chicken", 3), ("Air fryer", 1), ("Italian", 1)], tags);
        Assert.Equal([("Chicken", 1)], TagList.Count([With("chicken")], among: [With("Chicken"), With("Chicken"), With("chicken")]));
    }

    [Fact]
    public void A_recipe_has_to_have_every_chosen_tag()
    {
        var recipe = With("Chicken", "Slow cooker");
        Assert.True(TagList.HasAll(recipe, []));
        Assert.True(TagList.HasAll(recipe, ["chicken", "slow cooker"]));
        Assert.False(TagList.HasAll(recipe, ["Chicken", "Air fryer"]));
    }

    [Fact]
    public void The_households_own_tags_are_offered_when_the_recipe_mentions_them()
    {
        var fitting = TagList.Fitting(new("Gryte til påske", Ingredients: "kyllingfilet"), ["Middag", "Kylling", "Påske"]);
        Assert.Equal(["Kylling", "Påske"], fitting);
    }

    [Fact]
    public void Without_anything_typed_the_most_used_tags_are_offered()
    {
        var offered = TagList.Suggest("", ["Middag", "Italiensk", "Kylling"], ["Italiensk"]);
        Assert.Equal(["Middag", "Kylling"], offered.Take(2));
        Assert.DoesNotContain("Italiensk", offered);
    }

    [Fact]
    public void Typing_finds_tags_by_the_start_of_any_word_in_them()
    {
        Assert.Equal(["Cookies", "Slow cooker", "Pressure cooker"], TagList.Suggest("cook", ["Cookies"], []));
        Assert.Empty(TagList.Suggest("Something of our own", [], []));
    }

    [Fact]
    public void An_address_can_hold_any_tag()
    {
        Assert.Equal("", RecipeFilter.AddressOf(" ", [], false));
        Assert.Equal("?q=egg&tag=R%26B%20%2B%20more&tag=Gr%C3%B8t&descriptions=true", RecipeFilter.AddressOf("egg", ["R&B + more", "Grøt"], true));
    }
}
