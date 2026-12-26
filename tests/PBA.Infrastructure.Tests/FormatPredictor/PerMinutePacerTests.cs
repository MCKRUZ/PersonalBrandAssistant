using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// Google allows 600 videos.batchGetStats calls a minute. The pacer must hold the next call exactly until
// the oldest admission leaves the one-minute window, and never on the wall clock.
public class PerMinutePacerTests
{
    private static readonly DateTimeOffset Start = new(2026, 7, 15, 19, 0, 0, TimeSpan.Zero);

    private readonly TestClock _clock = new(Start);
    private readonly List<TimeSpan> _delays = [];
    private readonly TestOptionsMonitor<FormatPredictorOptions> _options = new(Options(3));

    private static FormatPredictorOptions Options(int perMinute) =>
        new() { Quota = new FormatPredictorQuotaOptions { BatchGetStatsPerMinute = perMinute } };

    private PerMinutePacer Pacer(Func<TimeSpan, CancellationToken, Task>? delay = null) =>
        new(_options, _clock, delay ?? ((d, _) =>
        {
            _delays.Add(d);
            _clock.Advance(d);
            return Task.CompletedTask;
        }));

    private static async Task CallsAsync(PerMinutePacer pacer, int count)
    {
        for (var i = 0; i < count; i++)
        {
            await pacer.WaitAsync(default);
        }
    }

    [Fact]
    public async Task WaitAsync_UnderLimit_NoDelay()
    {
        await CallsAsync(Pacer(), 3);

        Assert.Empty(_delays);
        Assert.Equal(Start, _clock.GetUtcNow());
    }

    [Fact]
    public async Task WaitAsync_LimitReached_WaitsUntilOldestLeavesWindow()
    {
        var pacer = Pacer();
        foreach (var at in new[] { 0, 10, 20 })
        {
            _clock.SetUtcNow(Start.AddSeconds(at));
            await pacer.WaitAsync(default);
        }

        _clock.SetUtcNow(Start.AddSeconds(30));
        await pacer.WaitAsync(default);

        Assert.Equal([TimeSpan.FromSeconds(30)], _delays);
        Assert.Equal(Start.AddSeconds(60), _clock.GetUtcNow());

        await pacer.WaitAsync(default);

        Assert.Equal([TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(10)], _delays);
        Assert.Equal(Start.AddSeconds(70), _clock.GetUtcNow());
    }

    [Fact]
    public async Task WaitAsync_WindowSlid_NoDelay()
    {
        var pacer = Pacer();
        await CallsAsync(pacer, 3);
        _clock.Advance(TimeSpan.FromSeconds(60));

        await CallsAsync(pacer, 3);

        Assert.Empty(_delays);
    }

    [Fact]
    public async Task WaitAsync_LimitReadOnEveryCall()
    {
        var pacer = Pacer();
        await CallsAsync(pacer, 3);
        _options.CurrentValue = Options(5);

        await pacer.WaitAsync(default);

        Assert.Empty(_delays);
    }

    [Fact]
    public async Task WaitAsync_CancelledWhileWaiting_ThrowsAndTakesNoSlot()
    {
        using var cts = new CancellationTokenSource();
        var cancelling = true;
        var pacer = Pacer((d, ct) =>
        {
            if (cancelling)
            {
                cts.Cancel();
                throw new OperationCanceledException(cts.Token);
            }

            _delays.Add(d);
            _clock.Advance(d);
            return Task.CompletedTask;
        });
        await CallsAsync(pacer, 3);

        // Cancelled 30 s after the others, so a slot it wrongly took would still be in the window at +60 s.
        _clock.Advance(TimeSpan.FromSeconds(30));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pacer.WaitAsync(cts.Token));

        cancelling = false;
        _clock.Advance(TimeSpan.FromSeconds(30));
        await CallsAsync(pacer, 3);
        Assert.Empty(_delays);
    }
}
