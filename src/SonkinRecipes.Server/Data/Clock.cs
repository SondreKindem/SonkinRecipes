namespace SonkinRecipes.Server.Data;

static class Clock
{
    /// <summary>
    /// The time for a new version, in whole milliseconds. It is always later than the version before,
    /// even when two saves share a millisecond.
    /// </summary>
    public static DateTimeOffset NowAfter(this TimeProvider time, DateTimeOffset? previous)
    {
        var now = DateTimeOffset.FromUnixTimeMilliseconds(time.GetUtcNow().ToUnixTimeMilliseconds());
        return previous is { } last && now <= last ? last.AddMilliseconds(1) : now;
    }
}
