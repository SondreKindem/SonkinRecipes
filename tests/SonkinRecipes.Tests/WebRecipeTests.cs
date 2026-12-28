using System.Net;
using AngleSharp.Html.Parser;
using SonkinRecipes.Core;
using SonkinRecipes.Server.Import;

namespace SonkinRecipes.Tests;

public class WebRecipeTests
{
    static WebRecipe.Result Read(string html) =>
        WebRecipe.Read(new HtmlParser().ParseDocument(html), new Uri("https://food.example/dinner/quiche"));

    static List<string> Lines(Recipe r) => r.Ingredients!.SelectMany(g => g.Items).Select(i => i.Text).ToList();
    static List<string> Steps(Recipe r) => r.Steps!.SelectMany(g => g.Items).Select(s => s.Text).ToList();

    public const string Embedded = """
        <!DOCTYPE html><html lang="nb-NO"><head><title>Quiche - Food</title>
        <meta property="og:site_name" content="Food">
        <script type="application/ld+json">
        {"@context":"https://schema.org","@graph":[{"@type":"WebPage","name":"Something else"},
         {"@type":["Recipe"],"name":"Taco &amp; ost-quiche","description":"God p&aring; fredag.","image":["/pictures/quiche.jpg"],
          "author":{"@type":"Person","name":"Kari"},"recipeYield":["4","4 porsjoner"],"prepTime":"PT20M","cookTime":"PT1H","totalTime":"PT1H20M",
          "recipeIngredient":["400 g kj&oslash;ttdeig","2 1/2 dl melk","salt"],
          "recipeInstructions":[{"@type":"HowToSection","name":"Bunn","itemListElement":[{"@type":"HowToStep","text":"<p>Kjevle ut deigen.</p>"}]},
           {"@type":"HowToSection","name":"Fyll","itemListElement":[{"@type":"HowToStep","text":"Stek kj&oslash;ttet."},{"@type":"HowToStep","text":"Hell over."}]}]}]}
        </script></head><body><h1>Quiche</h1></body></html>
        """;

    [Fact]
    public void Embedded_recipe_data_is_read()
    {
        var (recipe, images, _) = Read(Embedded);

        Assert.Equal("Taco & ost-quiche", recipe.Title);
        Assert.Equal("God på fredag.", recipe.Description);
        Assert.Equal(["400 g kjøttdeig", "2 1/2 dl melk", "salt"], Lines(recipe));
        Assert.Equal(2.5m, recipe.Ingredients![0].Items[1].Amount);
        Assert.Equal(["Bunn", "Fyll"], recipe.Steps!.Select(g => g.Name));
        Assert.Equal(["Kjevle ut deigen.", "Stek kjøttet.", "Hell over."], Steps(recipe));
        Assert.Equal((4m, 20m, 60m, 80m), (recipe.Servings, recipe.PrepMinutes, recipe.CookMinutes, recipe.TotalMinutes));
        Assert.Equal(("website", "Food", "Kari", "https://food.example/dinner/quiche"),
            (recipe.Source!.Kind, recipe.Source.Name, recipe.Source.Author, recipe.Source.Url));
        Assert.NotNull(recipe.Source.OriginalData);
        Assert.Equal("https://food.example/pictures/quiche.jpg", images[0].AbsoluteUri);
        Assert.Empty(RecipeRules.Validate(recipe));
    }

    [Fact]
    public void Names_inside_the_embedded_list_become_parts()
    {
        var recipe = Read("""
            <html><head><script type="application/ld+json">{"@type":"Recipe","name":"Tacopai","recipeIngredient":
            ["en porsjon paibunn","fyll:","400 g kjøttdeig","en halv paprika","halvannen dl melk"]}</script></head><body></body></html>
            """).Recipe;
        Assert.Equal([null, "Fyll"], recipe.Ingredients!.Select(g => g.Name));
        Assert.Equal([400m, .5m, 1.5m], recipe.Ingredients![1].Items.Select(i => i.Amount));
        Assert.Equal("dl", recipe.Ingredients[1].Items[2].Unit);
    }

    [Fact]
    public void Broken_embedded_data_does_not_stop_the_page_from_being_read()
    {
        var recipe = Read("""
            <html><head><script type="application/ld+json">{"@type":"Recipe", oops</script></head><body><h1>Soup</h1>
            <h2>Ingredients</h2><ul><li>1 l water</li><li>2 carrots</li></ul><h2>Instructions</h2><ol><li>Boil.</li></ol></body></html>
            """).Recipe;
        Assert.Equal("Soup", recipe.Title);
        Assert.Equal(["1 l water", "2 carrots"], Lines(recipe));
    }

    [Fact]
    public void Marked_up_lines_are_read()
    {
        var recipe = Read("""
            <html><body><div itemscope itemtype="https://schema.org/Recipe"><h1 itemprop="name">Bread</h1>
            <span itemprop="recipeIngredient">500 g flour</span><span itemprop="recipeIngredient">3 dl water</span>
            <div itemprop="recipeInstructions"><p>Knead.</p><p>Bake.</p></div></div></body></html>
            """).Recipe;
        Assert.Equal(["500 g flour", "3 dl water"], Lines(recipe));
        Assert.Equal(["Knead.", "Bake."], Steps(recipe));
    }

    [Fact]
    public void Rows_under_Norwegian_headings_are_read_and_tips_are_kept_apart()
    {
        var recipe = Read("""
            <html lang="no"><head><meta property="og:description" content="Søt og god."></head><body>
            <nav><a href="#i">Ingredienser</a><a href="#s">Slik gjør du</a></nav>
            <main><h1>Rocky road</h1><p>Enkel</p><p>20 min</p>
            <h2>Ingredienser</h2><div>Antall porsjoner</div><div>4</div>
            <h3>Rocky road:</h3>
            <div class="row"><span>25 g</span> <span>smør</span></div><div class="row"><span>100 g</span> <span>sjokolade</span></div>
            <h2>Slik gjør du:</h2><ol><li>Smelt smør.</li><li>Sett kjølig.</li></ol>
            <h3>Tips</h3><p>Kan fryses.</p>
            <h2>Flere oppskrifter</h2><ul><li>Kake</li><li>Suppe</li></ul></main></body></html>
            """).Recipe;
        Assert.Equal(["25 g smør", "100 g sjokolade"], Lines(recipe));
        Assert.Null(recipe.Ingredients![0].Name);
        Assert.Equal(["Smelt smør.", "Sett kjølig."], Steps(recipe));
        Assert.Equal((4m, 20m), (recipe.Servings, recipe.TotalMinutes));
        Assert.Contains("Kan fryses.", recipe.Description);
    }

    /// <summary>A blog the way a browser copies it: no embedded data, and the ingredients are talked through before the recipe.</summary>
    public const string Blog = """
        <html><body><h1>Chicken Curry</h1><p>We love this one.</p>
        <h2>Ingredients</h2><ul><li>Potatoes: red ones hold together.</li><li>Carrots</li><li>Curry bricks: any brand.</li></ul>
        <h2>How to make chicken curry</h2><ol><li>Chop.</li><li>Cook for 3 hours.</li></ol>
        <div class="card"><h2>Chicken Curry</h2><div><span>Servings: </span><span>6</span></div>
        <div><span>Prep Time </span><span>10 <span>minutes</span></span></div><div><span>Cook Time </span><span>4 hours</span></div><div><span>Total Time </span><span>4 hours 10 minutes</span></div>
        <h3>Ingredients</h3><ul><li><span>▢ </span><span>1</span> <span>lb</span> <span>red potatoes</span></li><li><span>▢ </span>2-3 carrots</li><li><span>▢ </span>1/2 cup broth</li></ul>
        <h3>Instructions</h3><ol><li>Put everything in the pot.</li><li>Cook on low for 4 hours.</li></ol></div>
        <h2>Comments</h2><ol><li>Lovely!</li><li>Too salty.</li></ol></body></html>
        """;

    [Fact]
    public void The_list_with_amounts_wins_over_one_that_is_only_talked_about()
    {
        var recipe = Read(Blog).Recipe;
        Assert.Equal("Chicken Curry", recipe.Title);
        Assert.Equal(["1 lb red potatoes", "2-3 carrots", "1/2 cup broth"], Lines(recipe));
        Assert.Equal((1m, "lb"), (recipe.Ingredients![0].Items[0].Amount, recipe.Ingredients[0].Items[0].Unit));
        Assert.Equal(["Put everything in the pot.", "Cook on low for 4 hours."], Steps(recipe));
        Assert.Equal((6m, 10m, 240m, 250m), (recipe.Servings, recipe.PrepMinutes, recipe.CookMinutes, recipe.TotalMinutes));
    }

    [Fact]
    public void A_copied_part_of_a_page_is_named_after_its_first_heading() => Assert.Equal("Soup", Read("""
        <html><body><h2>Soup</h2><h3>Ingredients</h3><ul><li>1 l water</li><li>2 carrots</li></ul><h3>Method</h3><ol><li>Boil.</li></ol></body></html>
        """).Recipe.Title);

    [Fact]
    public void A_page_without_a_list_is_kept_as_text()
    {
        var words = string.Join(' ', Enumerable.Repeat("Brown the meat slowly and add the stock.", 12));
        var recipe = Read($"<html><body><h1>Stew</h1><p>{words}</p></body></html>").Recipe;
        Assert.Equal("Stew", recipe.Title);
        Assert.False(recipe.HasStructure());
        Assert.Contains("Brown the meat slowly", recipe.Description);
    }

    [Fact]
    public void A_page_that_only_checks_for_robots_is_reported() =>
        Assert.Throws<ImportException>(() => Read("<html><head><title>One moment, please...</title></head><body><h1>One moment</h1><p>Please wait.</p></body></html>"));

    [Theory]
    [InlineData("127.0.0.1", false)]
    [InlineData("10.1.2.3", false)]
    [InlineData("172.20.0.1", false)]
    [InlineData("192.168.1.1", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("100.100.1.1", false)]
    [InlineData("0.0.0.0", false)]
    [InlineData("::1", false)]
    [InlineData("::ffff:192.168.1.1", false)]
    [InlineData("fd00::1", false)]
    [InlineData("fe80::1", false)]
    [InlineData("2002:c0a8:0101::1", false)]
    [InlineData("64:ff9b::a00:1", false)]
    [InlineData("93.184.216.34", true)]
    [InlineData("2606:2800:220:1::1", true)]
    public void Only_public_addresses_are_opened(string address, bool isPublic) =>
        Assert.Equal(isPublic, PageFetcher.IsPublic(IPAddress.Parse(address)));
}
