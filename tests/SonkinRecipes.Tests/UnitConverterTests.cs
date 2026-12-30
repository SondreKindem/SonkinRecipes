using System.Globalization;
using SonkinRecipes.Core;

namespace SonkinRecipes.Tests;

public class UnitConverterTests
{
    public UnitConverterTests() => CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

    [Theory]
    [InlineData("1 cup milk", "2.4 dl")]
    [InlineData("1/4 cup oil", "60 ml")]
    [InlineData("5 cups water", "1.2 l")]
    [InlineData("2-3 cups flour", "4.8–7.2 dl")]
    [InlineData("1 pint cream", "4.8 dl")]
    [InlineData("8 fl oz milk", "2.4 dl")]
    [InlineData("8 fl. oz. milk", "2.4 dl")]
    [InlineData("1 lb ground beef", "450 g")]
    [InlineData("3 pounds potatoes", "1.35 kg")]
    [InlineData("8 oz. pasta", "225 g")]
    [InlineData("1 oz cheese", "28 g")]
    [InlineData("1/4 oz yeast", "7 g")]
    [InlineData("1 cup (240 ml) milk", "2.4 dl")]
    public void Converts_to_metric(string line, string expected) =>
        Assert.Equal(expected, UnitConverter.Convert(IngredientParser.Parse(line), UnitSystem.Metric));

    [Theory]
    [InlineData("2,5 dl melk", "1 cup")]
    [InlineData("1 dl fløte", "6½ ss")]
    [InlineData("3 dl melk", "1¼ cups")]
    [InlineData("4 dl mel", "1⅔ cups")]
    [InlineData("1 l vann", "4¼ cups")]
    [InlineData("5 cl rom", "3⅓ ss")]
    [InlineData("5 ml vanilje", "1 ts")]
    [InlineData("400 g laks", "14 oz")]
    [InlineData("500 g mel", "1⅛ lb")]
    [InlineData("1 kg poteter", "2¼ lb")]
    [InlineData("5 g gjær", "0.18 oz")]
    [InlineData("3 desiliter melk", "1¼ cups")]
    [InlineData("240 milliliters milk", "1 cup")]
    [InlineData("1 deciliter cream", "6½ ss")]
    [InlineData("2 kilograms potatoes", "4½ lb")]
    [InlineData("100 grammes sugar", "3½ oz")]
    public void Converts_to_US(string line, string expected) =>
        Assert.Equal(expected, UnitConverter.Convert(IngredientParser.Parse(line), UnitSystem.Us, 1, "nb"));

    [Theory]
    [InlineData("2 tbsp dill")]
    [InlineData("4 eggs")]
    [InlineData("1 can tomatoes")]
    [InlineData("1 (14 oz) can tomatoes")]
    [InlineData("1 lb 4 oz beef")]
    [InlineData("1 cup/240 ml milk")]
    [InlineData("1 cup plus 2 tbsp flour")]
    [InlineData("1 kopp mel")]
    [InlineData("salt")]
    public void Leaves_what_it_cannot_be_sure_of(string line)
    {
        Assert.Null(UnitConverter.Convert(IngredientParser.Parse(line), UnitSystem.Metric));
        Assert.Null(UnitConverter.Convert(IngredientParser.Parse(line), UnitSystem.Us));
    }

    [Fact]
    public void Leaves_units_that_are_already_in_the_chosen_system()
    {
        Assert.Null(UnitConverter.Convert(IngredientParser.Parse("5 cl rum"), UnitSystem.Metric));
        Assert.Null(UnitConverter.Convert(IngredientParser.Parse("1 pint cream"), UnitSystem.Us));
        Assert.Null(UnitConverter.Convert(IngredientParser.Parse("1 cup milk"), UnitSystem.AsWritten));
    }

    [Theory]
    [InlineData("1 cup milk", "2.4 dl")]
    [InlineData("2 cups milk", "4.8 dl")]
    [InlineData("1 pound beef", "450 g")]
    [InlineData("2 pounds beef", "910 g")]
    [InlineData("1 Cup milk", "2.4 dl")]
    public void Reads_singular_and_plural(string line, string expected) =>
        Assert.Equal(expected, UnitConverter.Convert(IngredientParser.Parse(line), UnitSystem.Metric));

    [Theory]
    [InlineData("cup", 2, "en", "cups")]
    [InlineData("cups", 1, "en", "cup")]
    [InlineData("cups", 0.5, "en", "cup")]
    [InlineData("Cup", 1.5, "en", "Cups")]
    [InlineData("pinch", 2, null, "pinches")]
    [InlineData("boks", 2, "nb", "bokser")]
    [InlineData("kopper", 1, "nb", "kopp")]
    [InlineData("liter", 2, "nb", "liter")]
    [InlineData("liter", 2, "en", "liters")]
    [InlineData("tbsp", 2, "en", "tbsp")]
    [InlineData("fedd", 2, "nb", "fedd")]
    public void Unit_names_follow_the_number(string unit, double count, string? language, string expected) =>
        Assert.Equal(expected, IngredientParser.UnitFor(unit, (decimal)count, language));

    [Fact]
    public void Follows_the_servings() =>
        Assert.Equal("1.2 l", UnitConverter.Convert(IngredientParser.Parse("1 cup milk"), UnitSystem.Metric, 5));

    [Fact]
    public void Offers_the_practical_units_for_one_ingredient()
    {
        Assert.Equal(["10 ml", "⅔ tbsp"], Texts("2 tsp salt"));
        Assert.Equal(["480 ml", "4.8 dl", "0.5 l", "16 fl oz"], Texts("2 cups milk"));
        Assert.Equal(["0.5 kg", "17½ oz", "1⅛ lb"], Texts("500 g flour"));
        Assert.Empty(Texts("4 eggs"));

        static List<string> Texts(string line) => UnitConverter.Choices(IngredientParser.Parse(line)).Select(c => c.Text).ToList();
    }

    [Fact]
    public void Never_turns_volume_into_weight() =>
        Assert.Null(UnitConverter.ConvertTo(IngredientParser.Parse("1 cup flour"), "g"));

    [Fact]
    public void Finds_fluid_ounces_in_recipes_saved_before_they_were_known()
    {
        var old = new Ingredient { Text = "8 fl oz milk", Amount = 8, Item = "fl oz milk" };
        Assert.Equal(new IngredientParts("8", "fl oz", "milk"), IngredientParser.Split(old));
        Assert.Equal("2.4 dl", UnitConverter.Convert(old, UnitSystem.Metric));
    }

    [Theory]
    [InlineData("Bake at 350°F for 30 minutes.", "Bake at 175°C for 30 minutes.")]
    [InlineData("Bake at 350 degrees.", "Bake at 175°C.")]
    [InlineData("Heat to 350-375 degrees F.", "Heat to 175-190°C.")]
    [InlineData("Heat to 400F, then", "Heat to 205°C, then")]
    [InlineData("until it reaches 165°F", "until it reaches 74°C")]
    [InlineData("Bake at 350°F (175°C).", "Bake at 350°F (175°C).")]
    [InlineData("Bake at 180°C/350°F.", "Bake at 180°C/350°F.")]
    [InlineData("Bake at 200 degrees.", "Bake at 200 degrees.")]
    [InlineData("Add 2 C flour and 350 g fish.", "Add 2 C flour and 350 g fish.")]
    public void Converts_temperatures_to_metric(string text, string expected) =>
        Assert.Equal(expected, UnitConverter.Temperatures(text, UnitSystem.Metric));

    [Theory]
    [InlineData("Stek på 200 grader i 20 minutter.", "Stek på 390°F i 20 minutter.")]
    [InlineData("Stek ved 180–200 °C.", "Stek ved 355–390°F.")]
    [InlineData("kjernetemperatur 63 °C", "kjernetemperatur 145°F")]
    [InlineData("Frys ved -18 °C.", "Frys ved -18 °C.")]
    [InlineData("Skjær i 45 graders vinkel", "Skjær i 45 graders vinkel")]
    public void Converts_temperatures_to_US(string text, string expected) =>
        Assert.Equal(expected, UnitConverter.Temperatures(text, UnitSystem.Us));
}
