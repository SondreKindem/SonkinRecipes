using Android.Util;
using Microsoft.Extensions.Logging;

namespace SonkinRecipes.App;

/// <summary>Writes to the phone's own log, which "adb logcat -s SonkinRecipes" shows on a connected computer.</summary>
public sealed class PhoneLog : ILoggerProvider
{
    public ILogger CreateLogger(string category) => new Writer(category);

    public void Dispose() { }

    sealed class Writer(string category) : ILogger
    {
        // The framework's own chatter is only worth seeing when something is wrong.
        public bool IsEnabled(LogLevel level) =>
            level >= (category.StartsWith("SonkinRecipes", StringComparison.Ordinal) ? LogLevel.Information : LogLevel.Warning) && level != LogLevel.None;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? error, Func<TState, Exception?, string> text)
        {
            if (!IsEnabled(level)) return;
            var line = $"{category}: {text(state, error)}{(error is null ? "" : $"\n{error}")}";
            if (level >= LogLevel.Error) Android.Util.Log.Error("SonkinRecipes", line);
            else if (level == LogLevel.Warning) Android.Util.Log.Warn("SonkinRecipes", line);
            else Android.Util.Log.Info("SonkinRecipes", line);
        }
    }
}
