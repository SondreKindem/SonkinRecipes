using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using SonkinRecipes.Core;
using SonkinRecipes.Server.Data;

namespace SonkinRecipes.Server.Import;

public sealed record ModelFile(string Address, string Hash, long Size)
{
    public string Name => Address[(Address.LastIndexOf('/') + 1)..];
}

/// <summary>An AI model that this server can download and run itself. It copies the text in a picture, and nothing else.</summary>
/// <param name="Vision">The part of the model that sees the picture. It is a file of its own.</param>
public sealed record BuiltInModel(string Id, string Name, double MemoryGb, ModelFile Text, ModelFile Vision)
{
    public long Size => Text.Size + Vision.Size;

    // LightOnOCR-3 by LightOn, under the Apache 2.0 license, in the format that llama.cpp reads. The addresses name an
    // exact version, and a file with any other content is refused.
    public static readonly IReadOnlyList<BuiltInModel> All =
    [
        new("small", "Small", 2,
            new("https://huggingface.co/prithivMLmods/LightOnOCR-3-0.8B-GGUF/resolve/f611481b26ba00d786491c9681c33d14a21c4835/LightOnOCR-3-0.8B.Q4_K_M.gguf", "290ba9b31716a00dc1cbe1555a2776109f21ae3f4f5c177a2b543c9bc3eab12a", 529297504),
            new("https://huggingface.co/prithivMLmods/LightOnOCR-3-0.8B-GGUF/resolve/f611481b26ba00d786491c9681c33d14a21c4835/LightOnOCR-3-0.8B.mmproj-q8_0.gguf", "a8b9b3b01b6c780747b48e0807ef5b753c54f27aa4c23962c3c7d5ace2ed0233", 115923776)),
        new("large", "Large", 7,
            new("https://huggingface.co/prithivMLmods/LightOnOCR-3-4B-GGUF/resolve/8a5f9c3f8687860e052bf30efa043e33ea1ebcb7/LightOnOCR-3-4B.Q4_K_M.gguf", "65a9f78fd67102aeffa98790b3e3eeb33855ded764f94d1cdb42fd0532dda497", 2708804544),
            new("https://huggingface.co/prithivMLmods/LightOnOCR-3-4B-GGUF/resolve/8a5f9c3f8687860e052bf30efa043e33ea1ebcb7/LightOnOCR-3-4B.mmproj-q8_0.gguf", "fd5acde1a7a7439b3f9a720d3cead67378beeaabbecc57fe4b30a7f9b301b102", 366894656)),
    ];

    public static BuiltInModel? Find(string? id) => All.FirstOrDefault(m => m.Id == id);
}

/// <summary>Downloads the models that an admin asks for, and keeps them in the data folder.</summary>
public sealed class BuiltInModels(DataFolder data, HttpMessageHandler handler, ReadingSettingsStore settings, ILogger<BuiltInModels> logger) : BackgroundService
{
    sealed class Download(CancellationTokenSource stop)
    {
        public readonly CancellationTokenSource Stop = stop;
        public long Done;
        public string? Error;
        public Task Work = Task.CompletedTask;
    }

    readonly HttpClient _http = new(handler) { Timeout = Timeout.InfiniteTimeSpan };
    readonly ConcurrentDictionary<string, Download> _downloads = new();
    readonly CancellationTokenSource _closing = new();

    /// <summary>Goes on with a download that a restart cut short.</summary>
    protected override Task ExecuteAsync(CancellationToken stopping)
    {
        if (settings.Current is { Mode: ReadingModes.BuiltInAi } chosen && BuiltInModel.Find(chosen.BuiltInModel) is { } model) Get(model);
        return Task.CompletedTask;
    }

    public string PathOf(ModelFile file) => Path.Combine(data.Models, file.Name);

    // A file only gets its real name once all of it has arrived and been checked.
    static string PartOf(string path) => $"{path}.part";

    public bool IsReady(BuiltInModel model) => File.Exists(PathOf(model.Text)) && File.Exists(PathOf(model.Vision));

    public BuiltInModelInfo Describe(BuiltInModel model)
    {
        var download = _downloads.GetValueOrDefault(model.Id);
        var state = IsReady(model) ? ModelStates.Ready : download is { Error: null } ? ModelStates.Downloading : ModelStates.Absent;
        return new(model.Id, model.Name, model.Size, model.MemoryGb, state, download is null ? 0 : Interlocked.Read(ref download.Done), download?.Error);
    }

    /// <summary>Starts downloading, unless the model is here or on its way.</summary>
    public void Get(BuiltInModel model)
    {
        lock (_downloads)
        {
            if (IsReady(model) || _downloads.GetValueOrDefault(model.Id) is { Error: null }) return;
            var download = new Download(CancellationTokenSource.CreateLinkedTokenSource(_closing.Token));
            _downloads[model.Id] = download;
            download.Work = Task.Run(() => Fetch(model, download));
        }
    }

    /// <summary>Stops the download if there is one, and deletes the files.</summary>
    public async Task Remove(BuiltInModel model)
    {
        if (_downloads.TryRemove(model.Id, out var download))
        {
            await download.Stop.CancelAsync();
            await download.Work;
        }
        foreach (var path in new[] { PathOf(model.Text), PathOf(model.Vision) })
        {
            File.Delete(path);
            File.Delete(PartOf(path));
        }
    }

    async Task Fetch(BuiltInModel model, Download download)
    {
        try
        {
            Directory.CreateDirectory(data.Models);
            await Fetch(model.Text, download);
            await Fetch(model.Vision, download);
            logger.LogInformation("The AI model {Name} is ready.", model.Text.Name);
            _downloads.TryRemove(KeyValuePair.Create(model.Id, download));
        }
        catch (OperationCanceledException) when (download.Stop.IsCancellationRequested)
        {
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "The AI model {Name} could not be downloaded.", model.Text.Name);
            download.Error = e switch
            {
                InvalidDataException => "The download was damaged on the way. Try again.",
                HttpRequestException { StatusCode: not null } => "The model could not be downloaded, because huggingface.co refused.",
                HttpRequestException or OperationCanceledException when Interlocked.Read(ref download.Done) == 0 => "The server could not connect to huggingface.co. Check that it can reach the internet, and try again.",
                HttpRequestException or HttpIOException or OperationCanceledException => "The connection to huggingface.co broke. What has arrived is kept, so you can try again.",
                _ => "The model could not be stored. Check that the server has enough disk space.",
            };
        }
    }

    async Task Fetch(ModelFile file, Download download)
    {
        var path = PathOf(file);
        if (File.Exists(path))
        {
            Interlocked.Add(ref download.Done, file.Size);
            return;
        }
        var cancel = download.Stop.Token;
        var part = PartOf(path);
        var have = File.Exists(part) ? new FileInfo(part).Length : 0;
        if (have > file.Size) have = 0;
        if (have < file.Size)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, file.Address);
            if (have > 0) request.Headers.Range = new RangeHeaderValue(have, null);
            using var hurry = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            hurry.CancelAfter(TimeSpan.FromMinutes(1));
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, hurry.Token);
            response.EnsureSuccessStatusCode();
            // Not every server can start in the middle.
            if (response.StatusCode != HttpStatusCode.PartialContent) have = 0;
            await using var target = new FileStream(part, have == 0 ? FileMode.Create : FileMode.Append, FileAccess.Write);
            await using var source = await response.Content.ReadAsStreamAsync(cancel);
            Interlocked.Add(ref download.Done, have);
            var piece = new byte[1 << 17];
            while (true)
            {
                using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                patience.CancelAfter(TimeSpan.FromMinutes(1));
                var count = await source.ReadAsync(piece, patience.Token);
                if (count == 0) break;
                have += count;
                if (have > file.Size) break;
                await target.WriteAsync(piece.AsMemory(0, count), cancel);
                Interlocked.Add(ref download.Done, count);
            }
        }
        else Interlocked.Add(ref download.Done, have);

        string hash;
        await using (var whole = File.OpenRead(part)) hash = Convert.ToHexStringLower(await SHA256.HashDataAsync(whole, cancel));
        if (hash != file.Hash)
        {
            File.Delete(part);
            throw new InvalidDataException($"{file.Name} has an unexpected content.");
        }
        File.Move(part, path, overwrite: true);
    }

    public override void Dispose()
    {
        _closing.Cancel();
        _http.Dispose();
        base.Dispose();
    }
}
