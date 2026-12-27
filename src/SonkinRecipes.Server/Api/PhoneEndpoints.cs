using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using QRCoder;
using SonkinRecipes.Core;
using SonkinRecipes.Server.Auth;
using SonkinRecipes.Server.Components;

namespace SonkinRecipes.Server.Api;

public static class PhoneEndpoints
{
    const int MaxNameLength = 60;

    public static void MapPhones(this IEndpointRouteBuilder routes)
    {
        // The browser asks for this once someone who is signed in has agreed to let the app in.
        routes.MapPost("/api/auth/phone/code", (PhoneRequest request, ClaimsPrincipal person, PhoneCodes codes) =>
        {
            if (!PhoneCodes.IsChallenge(request.Challenge)) return Problem("Start signing in from the app again.");
            var name = request.Name?.Trim() is { Length: > 0 } given ? given[..Math.Min(given.Length, MaxNameLength)] : "Android phone";
            return Results.Ok(new PhoneCode(codes.Add(person.UserId(), name, person.CameFromProvider(), request.Challenge)));
        }).RequireAuthorization();

        routes.MapPost("/api/auth/phone/token", async (PhoneSignIn request, PhoneCodes codes, PhoneStore phones, CancellationToken cancel) =>
            codes.Take(request.Code, request.Verifier) is { } waiting
                ? Results.Ok(new PhoneToken(await phones.Add(waiting.UserId, waiting.PhoneName, waiting.FromProvider, cancel)))
                : Problem("That took too long. Sign in again."));

        var mine = routes.MapGroup("/api/phones").RequireAuthorization();

        mine.MapGet("/", async (ClaimsPrincipal person, PhoneStore phones, CancellationToken cancel) =>
            (await phones.List(person.UserId(), cancel)).Select(p => new ConnectedPhone(p.Id, p.Name, p.CreatedAt, p.LastUsedAt, p.Id == person.PhoneId())));

        mine.MapDelete("/{id}", async (string id, ClaimsPrincipal person, PhoneStore phones, CancellationToken cancel) =>
            await phones.Remove(person.UserId(), id, cancel) ? Results.NoContent() : Results.NotFound());

        // Points at a normal web page, because the camera app on many phones only opens those.
        mine.MapGet("/connect.svg", (HttpRequest request, SignInSettingsStore settings) =>
        {
            using var code = QRCodeGenerator.GenerateQrCode($"{AddressOf(request, settings)}/open-app", QRCodeGenerator.ECCLevel.M);
            using var picture = new SvgQRCode(code);
            return Results.Text(picture.GetGraphic(8), "image/svg+xml");
        });

        routes.MapGet("/open-app", (HttpRequest request, SignInSettingsStore settings) =>
            new RazorComponentResult<OpenApp>(new { Server = AddressOf(request, settings) }));
    }

    static string AddressOf(HttpRequest request, SignInSettingsStore settings) =>
        settings.Current.PublicUrl ?? $"{request.Scheme}://{request.Host}";

    static IResult Problem(string message) => Results.BadRequest(new ApiProblem(message));
}
