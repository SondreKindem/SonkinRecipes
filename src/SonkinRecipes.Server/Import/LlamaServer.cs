using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using SonkinRecipes.Core;

namespace SonkinRecipes.Server.Import;

/// <summary>Runs one of the built-in models.</summary>
public interface IModelRunner
{
    bool CanRun { get; }

    /// <summary>The text in a picture, as Markdown.</summary>
    Task<string> Copy(string model, string vision, byte[] jpeg, CancellationToken cancel);
}

/// <summary>
/// Runs a model with llama.cpp's own server, as a separate program that only this one can reach. It starts when there
/// is something to read, and stops when it has been idle for a while, so the memory is free most of the time.
/// </summary>
public sealed class LlamaServer(IConfiguration configuration, ILogger<LlamaServer> logger) : IModelRunner, IDisposable
{
    static readonly TimeSpan Idle = TimeSpan.FromMinutes(5), Start = TimeSpan.FromMinutes(5);

    // A page of text is about 1000 pieces. Small models sometimes repeat themselves without end.
    const int MaxAnswer = 3500, Context = 8192;

    readonly string? _program = FindProgram(configuration["LlamaServerPath"]);
    readonly string _key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    // A small computer can need many minutes for one picture.
    readonly HttpClient _http = new(new SocketsHttpHandler { UseProxy = false }) { Timeout = TimeSpan.FromMinutes(30) };
    readonly SemaphoreSlim _turn = new(1);
    readonly Queue<string> _said = new();
    Process? _process;
    Uri? _address;
    string? _model;
    Timer? _idle;

    public bool CanRun => _program is not null;

    /// <summary>The Docker image has the program in /llama, and release packages have it beside the server. Elsewhere it is found on the PATH.</summary>
    static string? FindProgram(string? chosen)
    {
        if (!string.IsNullOrWhiteSpace(chosen)) return File.Exists(chosen) ? Path.GetFullPath(chosen) : null;
        var name = OperatingSystem.IsWindows() ? "llama-server.exe" : "llama-server";
        return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Prepend("/llama").Prepend(Path.Combine(AppContext.BaseDirectory, "llama")).Select(folder => Path.Combine(folder, name)).FirstOrDefault(File.Exists);
    }

    public async Task<string> Copy(string model, string vision, byte[] jpeg, CancellationToken cancel)
    {
        await _turn.WaitAsync(cancel);
        try
        {
            _idle?.Change(Timeout.Infinite, Timeout.Infinite);
            await Ready(model, vision, cancel);
            return await Ask(jpeg, cancel);
        }
        catch (Exception e) when (e is HttpRequestException or IOException || (e is OperationCanceledException && !cancel.IsCancellationRequested))
        {
            var stopped = _process is not { HasExited: false };
            Kill();
            string last;
            lock (_said) last = string.Join('\n', _said);
            logger.LogWarning("The AI model's program said:\n{Lines}", last);
            throw new ImportException(stopped ? "The AI model stopped. This usually means that the server ran out of memory." : "The AI model took too long.", e);
        }
        catch (OperationCanceledException)
        {
            // Somebody threw the import away. The program would otherwise go on reading.
            Kill();
            throw;
        }
        finally
        {
            _idle ??= new(_ => _ = Stop());
            _idle.Change(Idle, Timeout.InfiniteTimeSpan);
            _turn.Release();
        }
    }

    async Task Ready(string model, string vision, CancellationToken cancel)
    {
        if (_process is { HasExited: false } && _model == model) return;
        Kill();
        if (_program is null) throw new ImportException("This server does not have the program that runs AI models.");

        var port = FreePort();
        // Two threads of the same core only get in each other's way.
        var threads = Environment.ProcessorCount > 4 ? Environment.ProcessorCount / 2 : Environment.ProcessorCount;
        var start = new ProcessStartInfo(_program)
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
            ArgumentList =
            {
                "--model", model, "--mmproj", vision, "--host", "127.0.0.1", "--port", $"{port}", "--threads", $"{threads}",
                "--ctx-size", $"{Context}", "--parallel", "1", "--cache-ram", "0", "--no-ui", "--offline",
            },
        };
        // Other programs on the same computer can see arguments, but not this.
        start.Environment["LLAMA_API_KEY"] = _key;
        // The program's libraries are beside it.
        if (OperatingSystem.IsLinux()) start.Environment["LD_LIBRARY_PATH"] = Path.GetDirectoryName(_program);
        lock (_said) _said.Clear();
        var process = new Process { StartInfo = start };
        process.OutputDataReceived += (_, e) => Hear(e.Data);
        process.ErrorDataReceived += (_, e) => Hear(e.Data);
        try
        {
            process.Start();
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            throw new ImportException("The program that runs AI models could not be started.", e);
        }
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        (_process, _model, _address) = (process, model, new($"http://127.0.0.1:{port}/"));

        for (var end = Environment.TickCount64 + (long)Start.TotalMilliseconds; ; await Task.Delay(200, cancel))
        {
            if (process.HasExited) throw new IOException($"The program ended with code {process.ExitCode}.");
            try
            {
                using var response = await _http.GetAsync(new Uri(_address, "health"), cancel);
                if (response.IsSuccessStatusCode) return;
            }
            catch (HttpRequestException)
            {
                // It is not listening yet.
            }
            if (Environment.TickCount64 > end) throw new IOException("The program did not get ready.");
        }
    }

    async Task<string> Ask(byte[] jpeg, CancellationToken cancel)
    {
        // The model was made for one task, so the picture is the whole question.
        var body = new JsonObject
        {
            ["messages"] = new JsonArray(new JsonObject
            {
                ["role"] = "user",
                ["content"] = new JsonArray(new JsonObject { ["type"] = "image_url", ["image_url"] = new JsonObject { ["url"] = $"data:image/jpeg;base64,{Convert.ToBase64String(jpeg)}" } }),
            }),
            ["chat_template_kwargs"] = new JsonObject { ["enable_thinking"] = false },
            ["temperature"] = 0, ["max_tokens"] = MaxAnswer, ["stream"] = false,
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(_address!, "v1/chat/completions")) { Content = JsonContent.Create(body) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _key);
        using var response = await _http.SendAsync(request, cancel);
        var answer = await response.Content.ReadAsStringAsync(cancel);
        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning("The AI model's program answered {Status}: {Answer}", (int)response.StatusCode, answer);
            throw new ImportException("The AI model could not read this picture.");
        }
        try
        {
            return JsonNode.Parse(answer)?["choices"]?[0]?["message"]?["content"]?.GetValue<string>() ?? "";
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or ArgumentOutOfRangeException)
        {
            throw new ImportException("The AI model could not read this picture.", e);
        }
    }

    void Hear(string? line)
    {
        if (line is null) return;
        logger.LogDebug("{Line}", line);
        lock (_said)
        {
            _said.Enqueue(line);
            if (_said.Count > 15) _said.Dequeue();
        }
    }

    static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    async Task Stop()
    {
        await _turn.WaitAsync();
        try
        {
            Kill();
        }
        finally
        {
            _turn.Release();
        }
    }

    void Kill()
    {
        if (_process is not { } process) return;
        (_process, _model) = (null, null);
        try
        {
            process.Kill();
            process.WaitForExit(5000);
        }
        catch (InvalidOperationException)
        {
            // It had already ended.
        }
        process.Dispose();
    }

    public void Dispose()
    {
        _idle?.Dispose();
        Kill();
        _http.Dispose();
    }
}
