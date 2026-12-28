using System.Net;
using System.Net.Http.Json;
using System.Text;
using SonkinRecipes.Core;
using SonkinRecipes.UI;

namespace SonkinRecipes.Tests;

public sealed class PlanningTests : IAsyncLifetime
{
    static readonly DateOnly Monday = new(2027, 1, 4);

    readonly TestServer _server = new();
    HttpClient _browser = null!;
    RecipeApi _api = null!;

    public async Task InitializeAsync()
    {
        _browser = await _server.Admin();
        _api = new(_browser);
    }

    public Task DisposeAsync()
    {
        _server.Dispose();
        return Task.CompletedTask;
    }

    static PlannedMeal Dinner(int day, string text) => new() { Date = Monday.AddDays(day), Meal = Meals.Dinner, Text = text };

    Task<HttpResponseMessage> Send(HttpMethod method, string path, string json) =>
        _browser.SendAsync(new(method, path) { Content = new StringContent(json, Encoding.UTF8, "application/json") });

    [Fact]
    public async Task Menus_are_saved_listed_with_the_names_of_their_dishes_and_changed()
    {
        var soup = await _api.Add(new() { Title = "Fiskesuppe" });
        var menu = await _api.AddMenu(new()
        {
            Title = " Friday with friends ", Servings = 6,
            Sections =
            [
                new() { Name = "Main", Items = [new() { RecipeId = soup.Id, Note = "small bowls" }, new() { Text = " " }] },
                new() { Name = "Side" },
                new() { Name = "Dessert", Items = [new() { Text = "Ice cream from the shop" }] },
            ],
        });
        Assert.Equal("Friday with friends", menu.Title);
        Assert.Equal(["Main", "Dessert"], menu.Sections!.Select(s => s.Name));
        var listed = Assert.Single(await _api.ListMenus());
        Assert.Equal(["Fiskesuppe", "Ice cream from the shop"], listed.Dishes);
        Assert.Equal((soup.Id, soup.Color), (Assert.Single(listed.Recipes!).Id, listed.Recipes![0].Color));

        var changed = await _api.UpdateMenu(menu with { Title = "Saturday" });
        Assert.Equal((menu.CreatedAt, "Saturday"), (changed.CreatedAt, (await _api.GetMenu(menu.Id))!.Title));
        var conflict = await Assert.ThrowsAsync<ApiException>(() => _api.UpdateMenu(menu with { Title = "Sunday" }));
        Assert.Equal(HttpStatusCode.Conflict, conflict.Status);
        Assert.Equal("Sunday", (await _api.UpdateMenu(menu with { Title = "Sunday", UpdatedAt = null })).Title);
    }

    [Fact]
    public async Task A_week_is_empty_until_something_is_planned()
    {
        var week = await _api.GetWeek(Monday);
        Assert.Equal((Monday, null, null), (week.StartDate, week.Entries, week.UpdatedAt));
        await _api.ChangeWeek(Monday, entries => entries.Add(Dinner(4, "Taco")));
        Assert.Equal([Dinner(4, "Taco")], (await _api.GetWeek(Monday)).Entries!);
        Assert.Null((await _api.GetWeek(Monday.AddDays(7))).Entries);
    }

    [Fact]
    public async Task Two_people_planning_at_once_keep_each_others_meals()
    {
        var old = await _api.GetWeek(Monday);
        await _api.ChangeWeek(Monday, entries => entries.Add(Dinner(0, "Soup")));
        old.Entries = [Dinner(1, "Fish")];
        var stale = await _browser.PutAsJsonAsync($"/api/weeks/{Monday:O}", old, RecipeJson.Options);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        // The change is made again when someone else gets in between.
        var tries = 0;
        await _api.ChangeWeek(Monday, entries =>
        {
            if (++tries == 1) _api.ChangeWeek(Monday, others => others.Add(Dinner(2, "Pizza"))).GetAwaiter().GetResult();
            entries.Add(Dinner(1, "Fish"));
        });
        Assert.Equal(2, tries);
        Assert.Equal(["Soup", "Pizza", "Fish"], (await _api.GetWeek(Monday)).Entries!.Select(e => e.Text));
    }

    [Fact]
    public async Task Deleting_a_recipe_or_menu_leaves_its_title_in_the_plans()
    {
        var soup = await _api.Add(new() { Title = "Fiskesuppe" });
        var cake = await _api.Add(new() { Title = "Kake" });
        var menu = await _api.AddMenu(new() { Title = "Friday", Sections = [new() { Items = [new() { RecipeId = soup.Id }, new() { RecipeId = cake.Id }] }] });
        var before = await _api.ChangeWeek(Monday, entries => entries.AddRange(
            [new() { Date = Monday, Meal = Meals.Dinner, RecipeId = soup.Id, Servings = 2 }, new() { MenuId = menu.Id }]));

        await _api.Delete(soup.Id);
        Assert.Equal([new() { Text = "Fiskesuppe" }, new() { RecipeId = cake.Id }], (await _api.GetMenu(menu.Id))!.Dishes());
        var after = await _api.GetWeek(Monday);
        Assert.Equal([new() { Date = Monday, Meal = Meals.Dinner, Text = "Fiskesuppe", Servings = 2 }, new() { MenuId = menu.Id }], after.Entries!);
        Assert.True(after.UpdatedAt > before.UpdatedAt);

        await _api.DeleteMenu(menu.Id);
        Assert.Null(await _api.GetMenu(menu.Id));
        Assert.Equal(["Fiskesuppe", "Friday"], (await _api.GetWeek(Monday)).Entries!.Select(e => e.Text));
    }

    [Fact]
    public async Task Nothing_can_link_to_what_is_not_there()
    {
        await Assert.ThrowsAsync<ApiException>(() => _api.AddMenu(new() { Title = "x", Sections = [new() { Items = [new() { RecipeId = "gone" }] }] }));
        await Assert.ThrowsAsync<ApiException>(() => _api.ChangeWeek(Monday, entries => entries.Add(new() { MenuId = "gone" })));
        Assert.Empty(await _api.ListMenus());
        Assert.Empty(await _api.ListByIds(["gone"]));
    }

    [Theory]
    [InlineData("POST", "menus", """{"title":" "}""")]
    [InlineData("POST", "menus", """{"title":"x","servings":0}""")]
    [InlineData("PUT", "weeks/2027-01-05", "{}")]
    [InlineData("PUT", "weeks/2027-01-04", """{"entries":[{"date":"2027-01-11","text":"x"}]}""")]
    [InlineData("PUT", "weeks/2027-01-04", """{"entries":[{"recipeId":"a","menuId":"b"}]}""")]
    [InlineData("PUT", "weeks/2027-01-04", """{"entries":[{"text":"x","servings":-1}]}""")]
    public async Task Refuses_what_breaks_the_format(string method, string path, string json) =>
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(new(method), $"/api/{path}", json)).StatusCode);

    [Fact]
    public async Task Null_lists_count_as_empty_and_extra_data_is_kept()
    {
        var saved = await Send(HttpMethod.Put, "/api/weeks/2027-01-04", """{"title":"Easter","entries":[null,{"text":" "}],"extra":{"mine":[1,null]}}""");
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        await _api.ChangeWeek(Monday, entries => entries.Add(Dinner(0, "Soup")));
        var stored = await _browser.GetStringAsync("/api/weeks/2027-01-04");
        Assert.Contains("\"title\":\"Easter\"", stored);
        Assert.Contains("\"extra\":{\"mine\":[1,null]}", stored);
        Assert.Equal(HttpStatusCode.OK, (await Send(HttpMethod.Post, "/api/menus", """{"title":"x","sections":[null,{"items":null},{"items":[null]}]}""")).StatusCode);
    }

    [Fact]
    public async Task Only_people_who_are_signed_in_see_plans()
    {
        var stranger = _server.Browser();
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.GetAsync("/api/menus")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await stranger.GetAsync("/api/weeks/2027-01-04")).StatusCode);
    }

    [Theory]
    [InlineData("2027-01-03", "2026-12-28")]
    [InlineData("2027-01-04", "2027-01-04")]
    [InlineData("2027-01-10", "2027-01-04")]
    public void Weeks_start_on_monday(string day, string start) => Assert.Equal(DateOnly.Parse(start), WeekPlan.StartOf(DateOnly.Parse(day)));
}
