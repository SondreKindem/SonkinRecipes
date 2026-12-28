using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using SonkinRecipes.Core;
using SonkinRecipes.Server.Auth;
using SonkinRecipes.Server.Data;
using SonkinRecipes.UI;

namespace SonkinRecipes.Tests;

public sealed class WeekSharingTests : IDisposable
{
    static readonly DateOnly Monday = new(2027, 1, 4);

    readonly TestServer _server = new();

    public void Dispose() => _server.Dispose();

    /// <summary>Someone who came in through the login provider, with their id.</summary>
    async Task<(string Id, RecipeApi Api, HttpClient Client)> Person(string name)
    {
        var user = await _server.WithUsers(users => users.SignInFromProvider("https://id.example.com", name, name, null, default));
        await using var scope = _server.Services.CreateAsyncScope();
        var token = await scope.ServiceProvider.GetRequiredService<PhoneStore>().Add(user.Id, "Phone", true, default);
        var client = _server.Browser();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (user.Id, new(client), client);
    }

    static Task<WeekPlan> Plan(RecipeApi api, string text, string? owner = null) =>
        api.ChangeWeek(Monday, entries => entries.Add(new() { Date = Monday, Meal = Meals.Dinner, Text = text }), owner);

    static async Task<string[]> Planned(RecipeApi api, string? owner = null) =>
        ((await api.GetWeek(Monday, owner)).Entries ?? []).Select(e => e.Text!).ToArray();

    [Fact]
    public async Task Everyone_has_weeks_of_their_own_that_others_cannot_reach()
    {
        var admin = await _server.Admin();
        var (kari, ola) = (await Person("Kari"), await Person("Ola"));
        await Plan(kari.Api, "Soup");
        Assert.Empty(await Planned(ola.Api));
        await Plan(ola.Api, "Fish");
        Assert.Equal(["Soup"], await Planned(kari.Api));

        // An admin is no exception, and a plan that is not shared looks like one that is not there.
        foreach (var client in new[] { ola.Client, admin })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/weeks/{Monday:O}?of={kari.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync($"/api/weeks/{Monday:O}?of={kari.Id}", new WeekPlan(), RecipeJson.Options)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.NotFound, (await ola.Client.GetAsync($"/api/weeks/{Monday:O}?of=nobody")).StatusCode);
        Assert.Equal(["Soup"], await Planned(kari.Api));
    }

    [Fact]
    public async Task People_who_are_added_plan_together_until_they_are_removed()
    {
        var (kari, ola, per) = (await Person("Kari"), await Person("Ola"), await Person("Per"));
        await kari.Api.ShareWeeks(ola.Id);
        await kari.Api.ShareWeeks(ola.Id);
        await Plan(kari.Api, "Soup");
        await Plan(ola.Api, "Fish", kari.Id);
        Assert.Equal(["Soup", "Fish"], await Planned(kari.Api));
        Assert.Empty(await Planned(ola.Api));

        // It only goes one way, and only to the one who was added.
        await Assert.ThrowsAsync<ApiException>(() => Planned(kari.Api, ola.Id));
        await Assert.ThrowsAsync<ApiException>(() => Planned(per.Api, kari.Id));
        Assert.Equal([("Ola", true), ("Per", false)], (await kari.Api.GetWeekSharing())!.People.Select(p => (p.Name, p.Added)));
        Assert.Equal("Kari", Assert.Single((await ola.Api.GetWeekSharing())!.Owners).Name);
        Assert.Empty((await per.Api.GetWeekSharing())!.Owners);

        await kari.Api.StopSharingWeeks(ola.Id);
        await Assert.ThrowsAsync<ApiException>(() => Plan(ola.Api, "Cake", kari.Id));
        Assert.Empty((await ola.Api.GetWeekSharing())!.Owners);
        Assert.Equal(["Soup", "Fish"], await Planned(kari.Api));
    }

    [Fact]
    public async Task People_can_leave_but_not_let_themselves_in()
    {
        var (kari, ola) = (await Person("Kari"), await Person("Ola"));
        await ola.Api.LeaveWeeks(kari.Id);
        await ola.Api.StopSharingWeeks(kari.Id);
        await Assert.ThrowsAsync<ApiException>(() => Planned(ola.Api, kari.Id));

        await kari.Api.ShareWeeks(ola.Id);
        await ola.Api.LeaveWeeks(kari.Id);
        await Assert.ThrowsAsync<ApiException>(() => Planned(ola.Api, kari.Id));
        await Assert.ThrowsAsync<ApiException>(() => kari.Api.ShareWeeks("nobody"));
        await Assert.ThrowsAsync<ApiException>(() => kari.Api.ShareWeeks(kari.Id));
        Assert.Equal(HttpStatusCode.Unauthorized, (await _server.Browser().GetAsync("/api/week-sharing")).StatusCode);
    }

    [Fact]
    public async Task Deleting_a_recipe_leaves_its_title_in_everyones_weeks()
    {
        var (kari, ola) = (await Person("Kari"), await Person("Ola"));
        var soup = await kari.Api.Add(new() { Title = "Fiskesuppe" });
        foreach (var api in new[] { kari.Api, ola.Api }) await api.ChangeWeek(Monday, entries => entries.Add(new() { RecipeId = soup.Id }));
        await kari.Api.Delete(soup.Id);
        Assert.Equal(["Fiskesuppe"], await Planned(kari.Api));
        Assert.Equal(["Fiskesuppe"], await Planned(ola.Api));
    }

    [Fact]
    public async Task Weeks_from_before_they_were_personal_are_copied_to_every_account()
    {
        // The database of an older version, with two accounts and the plan they had together.
        var options = new DbContextOptionsBuilder<AppDb>().UseSqlite($"Data Source={Path.Combine(_server.DataPath, "recipes.db")}").Options;
        await using (var old = new AppDb(options))
        {
            await old.GetService<IMigrator>().MigrateAsync("20261228100000_RecipeColors");
            foreach (var name in new[] { "Kari", "Ola" })
                await old.Database.ExecuteSqlAsync($"INSERT INTO Users (Id, Name, Issuer, Subject, IsAdmin, CreatedAt, LastSignInAt) VALUES ({name}, {name}, 'https://id.example.com', {name}, 0, '2026-12-27', '2026-12-27')");
            var json = """{"id":"week-2027-01-04","startDate":"2027-01-04","entries":[{"text":"Soup"}],"updatedAt":"2026-12-27T20:00:00+00:00"}""";
            await old.Database.ExecuteSqlAsync($"INSERT INTO Weeks (Id, Json) VALUES ('week-2027-01-04', {json})");
        }
        SqliteConnection.ClearAllPools();

        var (kari, ola) = (await Person("Kari"), await Person("Ola"));
        Assert.Equal(("Kari", "Ola"), (kari.Id, ola.Id));
        await Plan(kari.Api, "Fish");
        Assert.Equal(["Soup", "Fish"], await Planned(kari.Api));
        Assert.Equal(["Soup"], await Planned(ola.Api));
        Assert.Empty(await Planned((await Person("Per")).Api));
    }
}
