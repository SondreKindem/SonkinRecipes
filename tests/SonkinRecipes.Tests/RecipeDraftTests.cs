using System.Text.Json;
using SonkinRecipes.Core;
using SonkinRecipes.UI;

namespace SonkinRecipes.Tests;

public class RecipeDraftTests
{
    const string Imported = """
        {
          "format": "recipe/1", "id": "r1", "title": "Miso noodles", "description": "Fast.", "servings": 2,
          "ingredients": [{ "name": "Sauce", "items": [
            { "text": "a big spoon of miso", "amount": 1, "unit": "tbsp", "item": "miso" },
            { "text": "30g butter", "amount": 30, "unit": "g", "item": "butter" } ] }],
          "steps": [{ "items": [{ "text": "Melt.", "imageIds": ["p1"] }] }],
          "images": [{ "id": "p1", "file": "r1/p1.jpg" }],
          "source": { "kind": "image", "originalText": "Miso n00dles", "warnings": ["Check the miso"] },
          "extra": { "cost": { "nok": 40 } }
        }
        """;

    static Recipe Read(string json) => JsonSerializer.Deserialize<Recipe>(json, RecipeJson.Options)!;
    static string Write(Recipe recipe) => JsonSerializer.Serialize(recipe, RecipeJson.Options);

    [Fact]
    public void Saving_without_changes_keeps_everything_including_what_the_form_does_not_show()
    {
        var (recipe, errors) = new RecipeDraft(Read(Imported)).Build();
        Assert.Empty(errors);
        Assert.Equal(Write(Read(Imported)), Write(recipe));
    }

    [Fact]
    public void Changing_a_line_reads_its_amount_again()
    {
        var draft = new RecipeDraft(Read(Imported));
        draft.Ingredients[0].Items[0].Name = "2 tbsp miso";
        draft.Ingredients[0].Items[1].Amount = "some";
        var items = draft.Build().Recipe.Ingredients![0].Items;
        Assert.Equal(new Ingredient { Text = "2 tbsp miso", Amount = 2, Unit = "tbsp", Item = "miso" }, items[0]);
        Assert.Equal(new Ingredient { Text = "some g butter" }, items[1]);
    }

    [Fact]
    public void Turning_a_recipe_into_a_description_keeps_the_words_and_can_be_undone()
    {
        var draft = new RecipeDraft(Read(Imported));
        draft.KeepAsDescription();
        var asText = draft.Build().Recipe;
        Assert.Null(asText.Ingredients);
        Assert.Null(asText.Steps);
        Assert.Equal("Fast.\n\n**Sauce**\n\n- a big spoon of miso\n- 30g butter\n\nMelt.", asText.Description);

        draft.KeepAsIngredientsAndSteps();
        Assert.Equal(Write(Read(Imported)), Write(draft.Build().Recipe));
    }

    [Fact]
    public void A_title_is_enough_and_nothing_else_is_made_up()
    {
        var (recipe, errors) = new RecipeDraft(new Recipe()) { Title = " Waffles " }.Build();
        Assert.Empty(errors);
        Assert.Equal("""{"format":"recipe/1","id":"","title":"Waffles","source":{"kind":"manual"}}""", Write(recipe));
    }

    [Fact]
    public void Numbers_accept_a_comma_and_explain_what_is_wrong()
    {
        var draft = new RecipeDraft(new Recipe()) { Title = "Waffles", Servings = "2,5", TotalMinutes = "an hour" };
        var (recipe, errors) = draft.Build();
        Assert.Equal(2.5m, recipe.Servings);
        Assert.Equal(["Total minutes must be a number."], errors);
    }

    [Fact]
    public void Typed_tags_can_be_any_words_and_take_the_spelling_already_in_use()
    {
        var draft = new RecipeDraft(new() { Title = "Stew", Tags = ["Dinner"] }) { TagText = " slow cooker, grandma's best!, dinner,," };
        draft.AddTypedTags(["Slow cooker"]);
        Assert.Equal(["Dinner", "Slow cooker", "grandma's best!"], draft.Tags);
        Assert.Equal("", draft.TagText);
    }

    [Fact]
    public void A_tag_that_was_typed_but_not_added_is_saved_too()
    {
        var draft = new RecipeDraft(new() { Title = "Stew", Tags = ["Dinner"] }) { TagText = "Lamb" };
        Assert.Equal(["Dinner", "Lamb"], draft.Build().Recipe.Tags!);
    }
}
