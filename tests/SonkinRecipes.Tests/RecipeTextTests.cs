using SonkinRecipes.Core;

namespace SonkinRecipes.Tests;

public class RecipeTextTests
{
    static List<string> Lines(Recipe r) => (r.Ingredients ?? []).SelectMany(g => g.Items).Select(i => i.Text).ToList();
    static List<string> Steps(Recipe r) => (r.Steps ?? []).SelectMany(g => g.Items).Select(s => s.Text).ToList();

    [Fact]
    public void Markdown_headings_name_the_title_and_the_parts()
    {
        var recipe = RecipeText.Read("""
            Time: 20 minutes
            # MAISPLETTER med tilbehør

            ## Pletter
            - 2 gulrøtter
            - 1 ts salt

            ## Tilbehør
            - 1 frisk salat
            - og presset lime
            """).Recipe;
        Assert.Equal("Maispletter med tilbehør", recipe.Title);
        Assert.Equal(["Pletter", "Tilbehør"], recipe.Ingredients!.Select(g => g.Name));
        Assert.Equal(["2 gulrøtter", "1 ts salt", "1 frisk salat og presset lime"], Lines(recipe));
    }

    [Fact]
    public void Text_with_headings_is_sorted()
    {
        var recipe = RecipeText.Read("""
            Pancakes

            A family favourite.
            Serves 4. 

            Ingredients
            - 3 eggs
            - 2 dl flour
            salt to taste

            Method
            1. Whisk everything.
            2. Fry for 2 minutes on each side.
            """).Recipe;

        Assert.Equal("Pancakes", recipe.Title);
        Assert.Contains("A family favourite.", recipe.Description);
        Assert.Equal(["3 eggs", "2 dl flour", "salt to taste"], Lines(recipe));
        Assert.Equal(["Whisk everything.", "Fry for 2 minutes on each side."], Steps(recipe));
        Assert.Equal(2, recipe.Ingredients![0].Items[1].Amount);
        // Two minutes on each side is not how long the recipe takes.
        Assert.Null(recipe.TotalMinutes);
    }

    [Fact]
    public void Norwegian_text_without_headings_is_sorted_by_amounts_and_numbers()
    {
        var recipe = RecipeText.Read("""
            Vafler
            Tid: 30 minutter Porsjoner: 5

            3 egg
            1 ½ dl sukker
            4 dl melk

            1. Visp egg og sukker.
            2. Ha i resten.
            """).Recipe;

        Assert.Equal(("Vafler", 30m, 5m), (recipe.Title, recipe.TotalMinutes, recipe.Servings));
        Assert.Equal(1.5m, recipe.Ingredients![0].Items[1].Amount);
        Assert.Equal(2, Steps(recipe).Count);
    }

    [Fact]
    public void Parts_of_the_list_get_their_names()
    {
        var recipe = RecipeText.Read("""
            Cake

            Ingredients
            BASE:
            200 g butter
            2 eggs
            Icing:
            100 g sugar
            """).Recipe;

        Assert.Equal(["Base", "Icing"], recipe.Ingredients!.Select(g => g.Name));
    }

    [Fact]
    public void Text_without_a_recipe_in_it_keeps_every_word_in_the_description()
    {
        var recipe = RecipeText.Read("Grandma's stew\n\nBrown the meat, add whatever is in the fridge and wait.").Recipe;

        Assert.Equal("Grandma's stew", recipe.Title);
        Assert.Equal("Brown the meat, add whatever is in the fridge and wait.", recipe.Description);
        Assert.False(recipe.HasStructure());
    }

    [Fact]
    public void Steps_in_a_picture_are_found_when_their_full_stops_are_not()
    {
        static TextBlock Block(params string[] lines) => new(lines.Select(l => new TextLine(l) { Height = 20 }).ToList());
        var recipe = RecipeText.Read(
        [
            Block("2 gulrøtter", "3 ss olje", "pepper etter smak"),
            Block("Ha alle ingrediensene i en bakebolle", "og bland godt. La røren stå og svelle.", "2 Lag dressingen. Den blir søt eller syrlig,", "avhengig av yoghurten.", "3 Varm oljen i en stekepanne på middels varme."),
        ]).Recipe;
        Assert.Equal(3, Lines(recipe).Count);
        Assert.Equal(3, Steps(recipe).Count);
        Assert.StartsWith("Lag dressingen.", Steps(recipe)[1]);
    }

    [Theory]
    [InlineData("Tid: 20 minutter Porsjoner: 2", 20, 2)]
    [InlineData("1 t 30 min", 90, null)]
    [InlineData("Klar på 20-25 min", 25, null)]
    [InlineData("Serves 6", null, 6)]
    [InlineData("Bake for 20 minutes", null, null)]
    public void Only_lines_about_nothing_but_facts_are_taken(string line, int? minutes, int? servings)
    {
        var facts = new RecipeFacts();
        Assert.Equal(minutes is not null || servings is not null, facts.TakeWhole(line));
        Assert.Equal((minutes, servings), ((int?)facts.Total, (int?)facts.Servings));
    }

    [Theory]
    [InlineData("1a dl yoghurt", true)]
    [InlineData("Wa dl yoghurt", true)]
    [InlineData("4-½ ts salt", true)]
    [InlineData("1% dl milk", true)]
    [InlineData("14 dl milk", true)]
    [InlineData("dl milk", true)]
    [InlineData("1¼ dl yoghurt", false)]
    [InlineData("1/2 ts salt", false)]
    [InlineData("230 g mais", false)]
    [InlineData("pepper etter smak", false)]
    [InlineData("og presset lime", false)]
    public void Amounts_that_were_probably_misread_are_pointed_out(string line, bool doubtful) =>
        Assert.Equal(doubtful, AmountCheck.Problem(new(line)) is not null);
}
