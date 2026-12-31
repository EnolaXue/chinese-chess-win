namespace ChineseChess.Core.Engine;

/// <summary>
/// Computes the minimal extra delay needed so AI responses do not feel instantaneous
/// without adding any extra wait or CPU load when search already took long enough.
/// </summary>
public static class AiResponseTiming
{
    public static readonly TimeSpan DefaultMinimumResponseTime = TimeSpan.FromMilliseconds(1200);

    public static TimeSpan ComputeRemainingDelay(TimeSpan elapsed, TimeSpan? minimumResponseTime = null)
    {
        TimeSpan min = minimumResponseTime ?? DefaultMinimumResponseTime;
        if (elapsed >= min)
            return TimeSpan.Zero;
        return min - elapsed;
    }
}
