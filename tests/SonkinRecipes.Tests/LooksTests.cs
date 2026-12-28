using SonkinRecipes.UI;

namespace SonkinRecipes.Tests;

public class LooksTests
{
    [Theory]
    [InlineData("fish", "Middag", "Fisk")]
    [InlineData("fish", "Fiskekaker")]
    [InlineData("soup", "Fiskesuppe")]
    [InlineData("soup", "SUPPE", "Fisk")]
    [InlineData("cake", "Cake")]
    [InlineData("other", "Middag")]
    [InlineData("other")]
    public void A_drawn_plate_fits_the_first_tag_that_says_something(string drawing, params string[] tags) =>
        Assert.Equal(drawing, Looks.Drawing(tags));

    [Fact]
    public void Every_drawing_exists()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder.FullName, "SonkinRecipes.slnx"))) folder = folder.Parent!;
        foreach (var tag in new[] { "suppe", "fisk", "grøt", "pasta", "kjøtt", "salat", "frokost", "dessert", "kake", "brød", "" })
            Assert.True(File.Exists(Path.Combine(folder.FullName, "src/SonkinRecipes.UI/wwwroot/plates", $"{Looks.Drawing([tag])}.svg")), tag);
    }
}
