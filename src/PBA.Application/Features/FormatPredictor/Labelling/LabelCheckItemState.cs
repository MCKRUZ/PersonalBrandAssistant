using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Labelling;

/// <summary>A hand-check item with what the owner can see of its video now: the title is read live from the text
/// row, never copied, so it still disappears on the 30-day text clock.</summary>
internal sealed record LabelCheckItemState(LabelCheckItem Item, CohortVideo? Video, CohortVideoText? Text,
    int? DurationSeconds, CohortVideoFlags? Flags)
{
    /// <summary>Why an item can't be answered now, or null. A title change after the draw means the owner would judge
    /// a different title from the one the LLM labelled.</summary>
    public LabelCheckDropReason? WhyUnanswerable => Item.CohortVideoId is null || Video is null
        ? LabelCheckDropReason.VideoDeleted
        : Text is null ? LabelCheckDropReason.TitleGone
        : Video.TitleChangedAt > Item.CreatedAt ? LabelCheckDropReason.TitleChanged
        : null;

    public bool IsAnswered => Item.AnsweredAt is not null;

    /// <summary>Loads every item of a sample, tracked so commands can update them, ordered by position.</summary>
    public static async Task<IReadOnlyList<LabelCheckItemState>> LoadAsync(IAppDbContext db, Guid sampleId, CancellationToken ct)
    {
        var items = await db.LabelCheckItems.Where(i => i.SampleId == sampleId).OrderBy(i => i.Position).ToListAsync(ct);
        var ids = items.Where(i => i.CohortVideoId is not null).Select(i => i.CohortVideoId!.Value).ToList();
        var videos = await db.CohortVideos.AsNoTracking().Where(v => ids.Contains(v.Id)).ToDictionaryAsync(v => v.Id, ct);
        var texts = await db.CohortVideoText.AsNoTracking().Where(t => ids.Contains(t.CohortVideoId)).ToDictionaryAsync(t => t.CohortVideoId, ct);
        var durations = await db.CohortVideoMetadata.AsNoTracking().Where(m => ids.Contains(m.CohortVideoId))
            .ToDictionaryAsync(m => m.CohortVideoId, m => m.DurationSeconds, ct);
        var flags = await db.CohortVideoFlags.AsNoTracking().Where(f => ids.Contains(f.CohortVideoId)).ToDictionaryAsync(f => f.CohortVideoId, ct);
        return [.. items.Select(i => i.CohortVideoId is not { } id
            ? new LabelCheckItemState(i, null, null, null, null)
            : new LabelCheckItemState(i, videos.GetValueOrDefault(id), texts.GetValueOrDefault(id),
                durations.TryGetValue(id, out var d) ? d : null, flags.GetValueOrDefault(id)))];
    }
}
