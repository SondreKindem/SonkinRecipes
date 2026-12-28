using System.Collections.Concurrent;
using System.Threading.Channels;
using SonkinRecipes.Core;

namespace SonkinRecipes.Server.Import;

/// <summary>
/// Reads imports in the background, so nobody has to keep a page open. Links and text are quick and run side by
/// side. Pictures and AI use a lot of the machine, so those take turns.
/// </summary>
public sealed class ImportRunner(ImportStore store, ImportReader reader, ILogger<ImportRunner> logger) : BackgroundService
{
    readonly Channel<string> _waiting = Channel.CreateUnbounded<string>();
    readonly ConcurrentDictionary<string, CancellationTokenSource> _running = new();
    readonly SemaphoreSlim _pages = new(4);

    public void Start(string id) => _waiting.Writer.TryWrite(id);

    /// <summary>Stops work on an import that is being thrown away.</summary>
    public void Stop(string id)
    {
        if (_running.TryGetValue(id, out var work)) work.Cancel();
    }

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        foreach (var id in await store.Unfinished(stopping)) Start(id);
        await foreach (var id in _waiting.Reader.ReadAllAsync(stopping)) _ = Run(id, stopping);
    }

    async Task Run(string id, CancellationToken stopping)
    {
        using var work = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        // Somebody can press "Try again" while the last try is still being put away.
        while (!_running.TryAdd(id, work)) await Task.Delay(100, stopping);
        try
        {
            if (await store.Get(id, work.Token) is not { State: ImportStates.Working } draft) return;
            var isPage = draft.Kind != SourceKinds.Image;
            if (isPage) await _pages.WaitAsync(work.Token);
            try
            {
                await reader.Read(draft, work.Token);
                draft.State = ImportStates.Ready;
                draft.Seen = null;
                draft.Page = null;
            }
            catch (ImportException e)
            {
                Fail(draft, e.Message);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogError(e, "An import failed.");
                Fail(draft, "Something went wrong while reading this. The server's log says more.");
            }
            finally
            {
                if (isPage) _pages.Release();
            }
            await store.Update(draft, work.Token);
        }
        catch (OperationCanceledException)
        {
            // Removed by someone, or the server is stopping. In that case it starts again with the server.
        }
        catch (Exception e)
        {
            logger.LogError(e, "An import could not be stored.");
        }
        finally
        {
            _running.TryRemove(id, out _);
        }
    }

    static void Fail(ImportDraft draft, string message) => (draft.State, draft.Error, draft.Page) = (ImportStates.Failed, message, null);
}
