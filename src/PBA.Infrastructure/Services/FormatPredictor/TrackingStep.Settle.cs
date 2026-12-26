using Microsoft.EntityFrameworkCore;
using PBA.Application.Features.FormatPredictor.Tracking;

namespace PBA.Infrastructure.Services.FormatPredictor;

public sealed partial class TrackingStep
{
    // Gap 14: every video with a passed deadline and no row for that day, whatever its status, on any channel
    // that was enrolled (vanished ones included). The stored snapshots are the readings, so this pass and the
    // stats pass resolve the same way: the stored reading if one counts, else Missing.
    private async Task SettleDueAsync(RunState run, CancellationToken ct)
    {
        var early = run.T.EarlyReadingDay;
        var late = run.T.ReadingDay;
        var enrolled = db.CohortChannels.Where(c => c.EnrolledAt != null && c.Source == run.Source).Select(c => c.Id);
        var due = await db.CohortVideos.AsNoTracking()
            .Where(v => v.Source == run.Source && enrolled.Contains(v.CohortChannelId)
                && ((v.EarlySettleBy <= run.Now && !db.CohortVideoOutcomes.Any(o => o.CohortVideoId == v.Id && o.Day == early))
                    || (v.SettleBy <= run.Now && !db.CohortVideoOutcomes.Any(o => o.CohortVideoId == v.Id && o.Day == late))))
            .OrderBy(v => v.SettleBy)
            .Select(v => v.Id)
            .ToListAsync(ct);

        foreach (var chunk in due.Chunk(VideosPerCall))
        {
            await SaveWithFallbackAsync(run, chunk, (ids, c) => StageSettleAsync(run, ids, c), "settle", ct);
        }
    }

    private async Task<Tally> StageSettleAsync(RunState run, IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        var tally = new Tally();
        var videos = await db.CohortVideos.Where(v => ids.Contains(v.Id)).ToListAsync(ct);
        var readings = (await db.CohortVideoSnapshots.AsNoTracking().Where(s => ids.Contains(s.CohortVideoId)).ToListAsync(ct))
            .ToLookup(s => s.CohortVideoId, s => new ViewReading(s.CapturedAt, s.Views));
        foreach (var video in videos)
        {
            tally.OutcomesWritten += await settler.SettleAsync(video, [.. readings[video.Id]], run.T, run.Now, ct);
        }

        return tally;
    }
}
