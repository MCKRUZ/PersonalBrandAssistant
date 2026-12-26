using Microsoft.Extensions.Options;
using PBA.Infrastructure.Configuration;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Holds videos.batchGetStats calls to <see cref="FormatPredictorQuotaOptions.BatchGetStatsPerMinute"/> within
/// this process. The meter calls it before the quota guard, so it never holds the guard's lock. A call is in
/// the window while it was admitted less than a minute ago; a cancelled wait takes no slot.
/// </summary>
public sealed class PerMinutePacer
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly IOptionsMonitor<FormatPredictorOptions> _options;
    private readonly TimeProvider _timeProvider;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly Lock _sync = new();
    private readonly Queue<DateTimeOffset> _admitted = new();

    public PerMinutePacer(IOptionsMonitor<FormatPredictorOptions> options, TimeProvider timeProvider)
        : this(options, timeProvider, (d, ct) => Task.Delay(d, timeProvider, ct))
    {
    }

    // Tests pass a delay that advances their clock: TestClock has no timers, so Task.Delay would really sleep.
    internal PerMinutePacer(
        IOptionsMonitor<FormatPredictorOptions> options, TimeProvider timeProvider, Func<TimeSpan, CancellationToken, Task> delay)
    {
        _options = options;
        _timeProvider = timeProvider;
        _delay = delay;
    }

    public async Task WaitAsync(CancellationToken ct)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            TimeSpan wait;
            lock (_sync)
            {
                var now = _timeProvider.GetUtcNow();
                var limit = _options.CurrentValue.Quota.BatchGetStatsPerMinute;
                while (_admitted.Count > 0 && _admitted.Peek() <= now - Window)
                {
                    _admitted.Dequeue();
                }

                if (_admitted.Count < limit)
                {
                    _admitted.Enqueue(now);
                    return;
                }

                wait = _admitted.Peek() + Window - now;
            }

            await _delay(wait, ct);
        }
    }
}
