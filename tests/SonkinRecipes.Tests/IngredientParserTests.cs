using System.Globalization;
using SonkinRecipes.Core;

namespace SonkinRecipes.Tests;

public class IngredientParserTests
{
    [Theory]
    [InlineData("400 g salmon, in cubes", 400, null, "g", "salmon")]
    [InlineData("400g flour", 400, null, "g", "flour")]
    [InlineData("2-3 tbsp chopped dill", 2, 3.0, "tbsp", "chopped dill")]
    [InlineData("1–2 ss sukker", 1, 2.0, "ss", "sukker")]
    [InlineData("1 1/2 dl milk", 1.5, null, "dl", "milk")]
    [InlineData("1½ dl melk", 1.5, null, "dl", "melk")]
    [InlineData("½ ts salt", 0.5, null, "ts", "salt")]
    [InlineData("3/4 cup sugar", 0.75, null, "cup", "sugar")]
    [InlineData("2,5 dl fløte", 2.5, null, "dl", "fløte")]
    [InlineData("1 000 g mel", 1000, null, "g", "mel")]
    [InlineData("4 eggs", 4, null, null, "eggs")]
    [InlineData("2 store løk (hakket)", 2, null, null, "store løk")]
    [InlineData("en pose tacokrydder", 1, null, "pose", "tacokrydder")]
    [InlineData("halvannen dl melk", 1.5, null, "dl", "melk")]
    [InlineData("En halv finhakket paprika", 0.5, null, null, "finhakket paprika")]
    [InlineData("to store egg", 2, null, null, "store egg")]
    [InlineData("a pinch of salt", 1, null, "pinch", "of salt")]
    [InlineData("2 ts. kardemomme", 2, null, "ts", "kardemomme")]
    public void Reads_amount_unit_and_food(string line, double amount, double? max, string? unit, string item)
    {
        var read = IngredientParser.Parse(line);
        Assert.Equal(line, read.Text);
        Assert.Equal((decimal)amount, read.Amount);
        Assert.Equal((decimal?)max, read.AmountMax);
        Assert.Equal(unit, read.Unit);
        Assert.Equal(item, read.Item);
    }

    [Theory]
    [InlineData("salt and pepper")]
    [InlineData("a good lump of butter")]
    [InlineData("en stor løk")]
    [InlineData("to taste")]
    [InlineData("fire roasted tomatoes")]
    [InlineData("7up")]
    [InlineData("0 g sugar")]
    [InlineData("1/0 cup milk")]
    [InlineData("3-2 eggs")]
    [InlineData("1.000 g flour")]
    [InlineData("1/2/3 things")]
    [InlineData("99999999999999999999999999999999 g flour")]
    [InlineData("")]
    public void Leaves_out_what_it_cannot_be_sure_of(string line)
    {
        Assert.Equal(new Ingredient { Text = line }, IngredientParser.Parse(line));
    }

    [Theory]
    [InlineData("2-3 tbsp chopped dill", "2-3", "tbsp", "chopped dill")]
    [InlineData("1½ dl melk", "1½", "dl", "melk")]
    [InlineData("4 eggs", "4", "", "eggs")]
    [InlineData("en pose krydder", "en", "pose", "krydder")]
    [InlineData("salt", "", "", "salt")]
    public void Splits_into_columns_and_back(string line, string amount, string unit, string name)
    {
        var ingredient = IngredientParser.Parse(line);
        var parts = IngredientParser.Split(ingredient);
        Assert.Equal(new IngredientParts(amount, unit, name), parts);
        Assert.Equal(ingredient, IngredientParser.Join(parts));
    }

    [Fact]
    public void Shows_the_whole_line_when_amount_and_text_disagree()
    {
        var ingredient = new Ingredient { Text = "a big spoon of paprika", Amount = 1, Unit = "tbsp" };
        Assert.Equal(new IngredientParts("", "", "a big spoon of paprika"), IngredientParser.Split(ingredient));
    }

    [Fact]
    public void Accepts_a_unit_it_does_not_know_when_it_has_its_own_column()
    {
        var read = IngredientParser.Join(new("2", "store never", "spinat"));
        Assert.Equal(new Ingredient { Text = "2 store never spinat", Amount = 2, Unit = "store never", Item = "spinat" }, read);
        Assert.Equal(new IngredientParts("2", "store never", "spinat"), IngredientParser.Split(read));
    }

    [Theory]
    [InlineData("2-3 tbsp dill", 2, "4–6")]
    [InlineData("1 dl milk", 0.3333333, "0.33")]
    [InlineData("1 g saffron", 0.001, "0.001")]
    public void Scales_amounts(string line, double factor, string expected)
    {
        Assert.Equal(expected, IngredientParser.Scale(IngredientParser.Parse(line), (decimal)factor, CultureInfo.InvariantCulture));
    }
}
