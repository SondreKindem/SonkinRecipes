using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using SonkinRecipes.Core;
using SonkinRecipes.Server.Auth;
using SonkinRecipes.UI;

namespace SonkinRecipes.Tests;

public sealed class ShoppingTests : IDisposable
{
    readonly TestServer _server = new();

    public ShoppingTests() => CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

    public void Dispose() => _server.Dispose();

    async Task<(string Id, RecipeApi Api, HttpClient Client)> Person(string name)
    {
        var user = await _server.WithUsers(users => users.SignInFromProvider("https://id.example.com", name, name, null, default));
        await using var scope = _server.Services.CreateAsyncScope();
        var token = await scope.ServiceProvider.GetRequiredService<PhoneStore>().Add(user.Id, "Phone", true, default);
        var client = _server.Browser();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (user.Id, new(client), client);
    }

    static Recipe Recipe(string title, decimal? servings, params string[] lines) =>
        new() { Id = title, Title = title, Servings = servings, Ingredients = [new() { Items = lines.Select(IngredientParser.Parse).ToList() }] };

    static string[] Rows(UnitSystem system, params string[] lines) =>
        ShoppingRow.Combine(lines.Select(ShoppingItem.Parse)).Select(r => $"{r.Name}: {r.Amount(system)}").ToArray();

    [Theory]
    [InlineData("Onion: 3", "1 onion, chopped", "2 onions")]
    [InlineData("Tomato: 5", "1 tomato", "4 tomatoes")]
    [InlineData("Løk: 4", "3 stk løk", "1 løk")]
    [InlineData("Melk: 5 dl", "2 dl melk", "3 dl melk")]
    [InlineData("Milk: 1.5 l", "1 l milk", "5 dl milk")]
    [InlineData("Flour: 455 g", "455 g flour")]
    [InlineData("Sugar: 1½ cups", "1 cup sugar", "1/2 cup sugar")]
    [InlineData("Soy sauce: 1⅓ tbsp", "1 tbsp soy sauce", "1 tsp soy sauce")]
    [InlineData("Tomatoes: 400 g + 2 tins", "400 g tomatoes", "1 tin tomatoes", "1 tin tomatoes")]
    [InlineData("Garlic: 3–4 cloves", "1 clove garlic", "2-3 cloves garlic")]
    [InlineData("Butter: 100 g + more", "100 g butter", "butter, for frying")]
    [InlineData("Salt: ", "salt to taste", "Salt")]
    [InlineData("1 lb 4 oz beef: ", "1 lb 4 oz beef")]
    public void The_same_food_is_added_up(string expected, params string[] lines)
    {
        Assert.Equal([expected], Rows(UnitSystem.AsWritten, lines));
    }

    [Fact]
    public void Different_foods_stay_apart_and_units_follow_the_choice()
    {
        Assert.Equal(["Egg: 2", "Eggplant: 1"], Rows(UnitSystem.AsWritten, "2 egg", "1 eggplant"));
        Assert.Equal(["Milk: 4.8 dl"], Rows(UnitSystem.Metric, "1 cup milk", "1 cup milk"));
        Assert.Equal(["Milk: 2 cups"], Rows(UnitSystem.Us, "2.4 dl milk", "1 cup milk"));
    }

    [Fact]
    public void Amounts_follow_the_servings()
    {
        var items = ShoppingItem.From(Recipe("Soup", 4, "2 dl cream", "1 lb 4 oz beef", "salt"), 6).ToList();
        Assert.Equal([(3m, "cream"), (null, "1.5 × 1 lb 4 oz beef"), (null, "salt")], items.Select(i => (i.Amount, i.Name)));
        Assert.All(items, i => Assert.Equal(("Soup", "Soup"), (i.RecipeId, i.RecipeTitle)));

        // Without a number of servings there is nothing to compare with.
        Assert.Equal(2, ShoppingItem.From(Recipe("Soup", null, "2 dl cream"), 6).Single().Amount);
    }

    [Fact]
    public void What_is_ticked_off_is_not_put_together_with_what_is_left()
    {
        var bought = ShoppingItem.Parse("1 onion") with { Done = true };
        Assert.Equal(["1", "2"], ShoppingRow.Combine([bought, ShoppingItem.Parse("2 onions")]).Select(r => r.Amount(UnitSystem.AsWritten)));
    }

    [Fact]
    public async Task Things_are_added_ticked_and_removed()
    {
        var (_, api, client) = await Person("Kari");
        Assert.Empty((await api.GetShoppingList())!.Items);
        var items = (await api.AddToShoppingList([ShoppingItem.Parse("2 l milk") with { Done = true }, ShoppingItem.Parse("bread"), new() { Name = " " }])).Items;
        Assert.Equal([("milk", 2m, false), ("bread", null, false)], items.Select(i => (i.Name, i.Amount, i.Done)));

        await api.TickShopping([items[0].Id, "gone"], true);
        Assert.Equal([true, false], (await api.GetShoppingList())!.Items.Select(i => i.Done));
        await api.TickShopping([items[0].Id], false);
        Assert.Equal("bread", Assert.Single((await api.RemoveFromShoppingList([items[0].Id])).Items).Name);

        await Assert.ThrowsAsync<ApiException>(() => api.AddToShoppingList([new() { Name = "milk", Amount = -1 }]));
        await Assert.ThrowsAsync<ApiException>(() => api.AddToShoppingList(Enumerable.Repeat(new ShoppingItem { Name = "milk" }, ShoppingRules.MaxItems).ToList()));
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/shopping/remove", new { })).StatusCode);
        Assert.Single((await api.GetShoppingList())!.Items);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _server.Browser().GetAsync("/api/shopping")).StatusCode);
    }

    [Fact]
    public async Task Two_people_can_tick_things_off_at_once()
    {
        var (kari, ola) = (await Person("Kari"), await Person("Ola"));
        await kari.Api.ShareWeeks(ola.Id);
        var items = (await kari.Api.AddToShoppingList(Enumerable.Range(1, 12).Select(n => new ShoppingItem { Name = $"thing {n}" }).ToList())).Items;
        await Task.WhenAll(items.Select((item, n) => n % 2 == 0 ? kari.Api.TickShopping([item.Id], true) : ola.Api.TickShopping([item.Id], true, kari.Id)));
        Assert.All((await kari.Api.GetShoppingList())!.Items, i => Assert.True(i.Done));
    }

    [Fact]
    public async Task Only_people_who_are_added_to_the_weeks_reach_the_list()
    {
        var (kari, ola) = (await Person("Kari"), await Person("Ola"));
        await kari.Api.AddToShoppingList([ShoppingItem.Parse("bread")]);
        Assert.Null(await ola.Api.GetShoppingList(kari.Id));
        await Assert.ThrowsAsync<ApiException>(() => ola.Api.AddToShoppingList([ShoppingItem.Parse("cake")], kari.Id));

        await kari.Api.ShareWeeks(ola.Id);
        await ola.Api.AddToShoppingList([ShoppingItem.Parse("cake")], kari.Id);
        Assert.Equal(["bread", "cake"], (await kari.Api.GetShoppingList())!.Items.Select(i => i.Name));
        Assert.Empty((await ola.Api.GetShoppingList())!.Items);
        Assert.Null(await kari.Api.GetShoppingList(ola.Id));

        await kari.Api.StopSharingWeeks(ola.Id);
        Assert.Null(await ola.Api.GetShoppingList(kari.Id));
    }

    [Fact]
    public async Task A_week_gives_its_recipes_and_those_in_its_menus()
    {
        var (_, api, _) = await Person("Kari");
        var monday = new DateOnly(2027, 1, 4);
        var soup = await api.Add(Recipe("Soup", 4, "1 onion"));
        var cake = await api.Add(Recipe("Cake", 8, "3 eggs"));
        var menu = await api.AddMenu(new() { Title = "Party", Servings = 10, Sections = [new() { Items = [new() { RecipeId = cake.Id }, new() { Text = "Coffee" }] }] });
        var plan = await api.ChangeWeek(monday, entries => entries.AddRange([
            new() { RecipeId = cake.Id },
            new() { Date = monday.AddDays(2), Meal = Meals.Dinner, MenuId = menu.Id },
            new() { Date = monday, Meal = Meals.Dinner, RecipeId = soup.Id, Servings = 2 },
            new() { Date = monday.AddDays(1), Text = "Leftovers" }]));

        var week = await PlannedWeek.Load(api, plan);
        Assert.Equal([new(soup.Id, 2, "Mon", true), new(cake.Id, 10, "Wed"), new(cake.Id, null)], await week.ToShopFor(api, monday.AddDays(2)));
        // Nothing has passed in a week that is not this one.
        Assert.All(await week.ToShopFor(api, monday.AddDays(20)), dish => Assert.False(dish.Skipped));
    }
}
