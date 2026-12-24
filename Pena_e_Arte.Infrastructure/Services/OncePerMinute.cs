namespace Pena_e_Arte.Infrastructure.Services;

/// <summary>For a warning that every request would repeat: at most one a minute per pod, with how many it stands for.</summary>
internal sealed class OncePerMinute(TimeProvider time)
{
    private long _lastTicks = long.MinValue / 2;
    private long _since;

    public bool IsDue(out long count)
    {
        count = Interlocked.Increment(ref _since);
        long now = time.GetUtcNow().UtcTicks;
        long last = Interlocked.Read(ref _lastTicks);
        if (now - last < TimeSpan.TicksPerMinute || Interlocked.CompareExchange(ref _lastTicks, now, last) != last)
            return false;

        Interlocked.Exchange(ref _since, 0);
        return true;
    }
}
