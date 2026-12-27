using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using SonkinRecipes.Core;
using SonkinRecipes.Reading;
using SonkinRecipes.Server.Auth;
using SonkinRecipes.Server.Data;
using SonkinRecipes.Server.Import;

namespace SonkinRecipes.Server.Api;

public static class ImportEndpoints
{
    const int MaxPictures = 10, MaxTextLength = 100_000, StoredSide = 2600;
    const int MaxSeenLength = 2 * 1024 * 1024;
    const long MaxUpload = (long)MaxPictures * ImageStore.MaxBytes;

    static readonly string Models = Path.Combine(AppContext.BaseDirectory, "Models");

    public static void AddImports(this IServiceCollection services)
    {
        services.AddSingleton<ReadingSettingsStore>();
        services.AddSingleton<ImportStore>();
        services.AddSingleton(_ => new PageFetcher(PageFetcher.PublicOnly()));
        services.AddSingleton(_ => new AiReader(new SocketsHttpHandler { AllowAutoRedirect = false }));
        services.AddSingleton<IPictureReader>(_ => new PictureReader(Models));
        services.AddSingleton<ImportReader>();
        services.AddSingleton<ImportRunner>();
        services.AddHostedService(all => all.GetRequiredService<ImportRunner>());
    }

    public static void MapImports(this IEndpointRouteBuilder routes)
    {
        var imports = routes.MapGroup("/api/imports").RequireAuthorization();

        imports.MapGet("/", (ImportStore store, CancellationToken cancel) => store.List(cancel));

        // What happens to a picture, so people know before they pick one.
        imports.MapGet("/reading", (ReadingSettingsStore settings) => new ReadingInfo(settings.Current.Mode, settings.Current.InBrowser));

        // The files a browser needs to read pictures itself.
        imports.MapGet("/models/{file}", (string file) => file is "PP-OCRv6_det_tiny.onnx" or "PP-OCRv6_rec_tiny.onnx" or "ppocrv6_tiny_dict.txt"
            ? Results.File(Path.Combine(Models, file), "application/octet-stream", lastModified: File.GetLastWriteTimeUtc(Path.Combine(Models, file))) : Results.NotFound());

        imports.MapPost("/link", async (LinkImport link, ImportStore store, ImportRunner runner, CancellationToken cancel) =>
        {
            var address = link.Url?.Trim() ?? "";
            if (!address.Contains("://")) address = $"https://{address}";
            if (!RecipeRules.IsWebAddress(address) || !new Uri(address).Host.Contains('.')) return Problem("That does not look like a link to a web page.");
            return Started(await store.Add(SourceKinds.Website, new() { Url = address }, [], cancel), runner);
        });

        imports.MapPost("/text", async (TextImport import, ImportStore store, ImportRunner runner, CancellationToken cancel) =>
        {
            if (string.IsNullOrWhiteSpace(import.Text)) return Problem("Paste the text of the recipe first.");
            if (import.Text.Length > MaxTextLength) return Problem("This text is too long for one recipe.");
            return Started(await store.Add(SourceKinds.Text, new() { OriginalText = import.Text.Trim() }, [], cancel), runner);
        });

        // Pictures of one recipe, in reading order. "seen" is what the device read in them, if it did.
        imports.MapPost("/pictures", async (HttpRequest request, ImportStore store, ImportRunner runner, CancellationToken cancel) =>
        {
            if (!request.HasFormContentType) return Problem("Send the pictures as a form.");
            var form = await request.ReadFormAsync(new FormOptions { MultipartBodyLengthLimit = MaxUpload, ValueLengthLimit = MaxSeenLength }, cancel);
            if (form.Files.Count == 0) return Problem("Choose a picture first.");
            if (form.Files.Count > MaxPictures) return Problem($"One recipe can have at most {MaxPictures} pictures.");

            List<byte[]> pictures = [];
            foreach (var file in form.Files)
            {
                if (file.Length > ImageStore.MaxBytes) return Problem("A picture can be at most 15 MB.");
                using var data = new MemoryStream();
                await file.CopyToAsync(data, cancel);
                if (ImageStore.ExtensionOf(data.ToArray()) is null) return Problem("That file is not a JPEG, PNG, WebP or GIF image.");
                try
                {
                    pictures.Add(Pictures.Jpeg(data.ToArray(), StoredSide));
                }
                catch (ImportException e)
                {
                    return Problem(e.Message);
                }
            }
            return Started(await store.Add(SourceKinds.Image, new(), pictures, cancel, SeenIn(form["seen"], pictures.Count)), runner);
        }).WithMetadata(new RequestSizeLimitAttribute(MaxUpload + 1024 * 1024));

        imports.MapGet("/{id}", async (string id, ImportStore store, CancellationToken cancel) =>
            await store.Get(id, cancel) is { } draft ? Results.Ok(WithoutData(draft)) : Results.NotFound());

        imports.MapPost("/{id}/retry", async (string id, ImportStore store, ImportRunner runner, CancellationToken cancel) =>
        {
            if (await store.Get(id, cancel) is not { State: ImportStates.Failed } draft) return Results.NotFound();
            (draft.State, draft.Error) = (ImportStates.Working, null);
            await store.Update(draft, cancel);
            return Started(draft, runner);
        });

        // Saves the checked recipe under the import's id. The import is gone after that.
        imports.MapPost("/{id}/save", async (string id, Recipe recipe, AppDb db, RecipeStore recipes, ImportStore store, CancellationToken cancel) =>
        {
            if (await store.Get(id, cancel) is not { } draft || await db.Imports.FindAsync([id], cancel) is not { } row) return Results.NotFound();
            if (draft.State == ImportStates.Working) return Problem("This recipe is still being read.");

            // People can correct where it came from. The original itself is the server's to keep.
            var source = draft.Recipe.Source!;
            (source.Name, source.Author, source.Url, source.Warnings) = (recipe.Source?.Name, recipe.Source?.Author, recipe.Source?.Url, recipe.Source?.Warnings);
            recipe.Source = source;
            recipe.Images = draft.Recipe.Images;
            RecipeRules.Normalize(recipe);
            var errors = RecipeRules.Validate(recipe);
            if (errors.Count > 0) return Problem(string.Join(' ', errors));

            db.Imports.Remove(row);
            return Results.Ok(await recipes.Add(recipe, cancel, id));
        });

        imports.MapDelete("/{id}", async (string id, ImportStore store, ImportRunner runner, CancellationToken cancel) =>
        {
            runner.Stop(id);
            return await store.Delete(id, cancel) ? Results.NoContent() : Results.NotFound();
        });

        imports.MapGet("/{id}/images/{imageId}", async (
            string id, string imageId, HttpResponse response, ImportStore store, ImageStore images, CancellationToken cancel) =>
        {
            var image = (await store.Get(id, cancel))?.Recipe.Images?.FirstOrDefault(i => i.Id == imageId);
            if (images.Find(image?.File) is not { } file) return Results.NotFound();
            response.Headers.CacheControl = "private, max-age=31536000, immutable";
            return Results.File(file.Path, file.ContentType);
        });

        var settings = routes.MapGroup("/api/settings/reading").RequireAuthorization(Authentication.AdminPolicy);

        settings.MapGet("/", (ReadingSettingsStore store) => WithoutKey(store.Current));

        settings.MapPut("/", async (ReadingSettings wanted, ReadingSettingsStore store, CancellationToken cancel) =>
        {
            var next = Merge(wanted, store.Current);
            if (Check(next) is { } problem) return problem;
            await store.Save(next, cancel);
            return Results.Ok(WithoutKey(next));
        });

        // Tries settings before they are saved.
        settings.MapPost("/test", async (ReadingSettings wanted, ReadingSettingsStore store, AiReader ai, CancellationToken cancel) =>
        {
            var next = Merge(wanted, store.Current);
            return Check(next) ?? Results.Ok(ReadingModes.UsesAi(next.Mode)
                ? await ai.Test(next, cancel) : new AiTestResult(true, "There is nothing to test without an AI model."));
        });
    }

    /// <summary>The page never receives the key, so an empty one means "keep it", but only for the same address.</summary>
    static ReadingSettings Merge(ReadingSettings wanted, ReadingSettings current)
    {
        var next = new ReadingSettings { Mode = wanted.Mode, InBrowser = wanted.InBrowser, AiAddress = Clean(wanted.AiAddress)?.TrimEnd('/'), AiModel = Clean(wanted.AiModel) };
        next.AiKey = Clean(wanted.AiKey) ?? (next.AiAddress == current.AiAddress ? current.AiKey : null);
        return next;
    }

    static IResult? Check(ReadingSettings s)
    {
        if (s.Mode is not (ReadingModes.Off or ReadingModes.Text or ReadingModes.LocalAi or ReadingModes.HostedAi)) return Problem("Choose how pictures are read.");
        if (s.AiAddress is not null && !RecipeRules.IsWebAddress(s.AiAddress)) return Problem("The address of the AI service must start with http:// or https://.");
        if (ReadingModes.UsesAi(s.Mode) && (s.AiAddress is null || s.AiModel is null)) return Problem("The AI service needs an address and the name of a model.");
        return null;
    }

    static ReadingSettings WithoutKey(ReadingSettings s) => s with { AiKey = null, HasAiKey = s.AiKey is not null };

    /// <summary>Text that does not fit the pictures is ignored, and the server reads them instead.</summary>
    static List<SeenPicture>? SeenIn(string? json, int pictures)
    {
        if (string.IsNullOrEmpty(json) || json.Length > MaxSeenLength) return null;
        try
        {
            var seen = JsonSerializer.Deserialize<List<SeenPicture>>(json, RecipeJson.Options);
            return seen?.Count == pictures && seen.All(s => s is not null && s.IsUsable()) ? seen : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    static ImportDraft WithoutData(ImportDraft draft)
    {
        draft = draft with { Seen = null };
        // Kept with the recipe, but of no use on screen.
        if (draft.Recipe.Source is { } source) source.OriginalData = null;
        return draft;
    }

    static IResult Started(ImportDraft draft, ImportRunner runner)
    {
        runner.Start(draft.Id);
        return Results.Accepted($"/api/imports/{draft.Id}", WithoutData(draft));
    }

    static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    static IResult Problem(string message) => Results.BadRequest(new ApiProblem(message));
}
