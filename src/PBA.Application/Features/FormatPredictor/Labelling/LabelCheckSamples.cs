using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Domain.Entities.FormatPredictor;

namespace PBA.Application.Features.FormatPredictor.Labelling;

internal static class LabelCheckSamples
{
    /// <summary>The gate is shown only once the sample is closed.</summary>
    public static async Task<LabelCheckSampleDto> ToDtoAsync(IAppDbContext db, LabelCheckSample s, CancellationToken ct)
    {
        var answered = await db.LabelCheckItems.CountAsync(i => i.SampleId == s.Id && i.AnsweredAt != null, ct);
        return ToDto(s, answered);
    }

    /// <summary>The formats the version's prompt listed, active or not now, so a later switch-off can't force a
    /// disagreement. Ordered by key.</summary>
    public static async Task<IReadOnlyList<FormatDefinition>> FormatsOfVersionAsync(IAppDbContext db, LabelCheckSample s,
        CancellationToken ct)
    {
        var record = await db.LabellerVersionRecords.AsNoTracking()
            .SingleOrDefaultAsync(r => r.Source == s.Source && r.LabellerVersion == s.LabellerVersion, ct);
        var ids = record?.FormatIds.ToList() ?? [];
        var formats = await db.FormatDefinitions.AsNoTracking().Where(f => ids.Contains(f.Id)).ToListAsync(ct);
        return [.. formats.OrderBy(f => f.Key, StringComparer.Ordinal)];
    }

    public static LabelCheckSampleDto ToDto(LabelCheckSample s, int answered) => new(s.Id, s.LabellerVersion, s.Source,
        s.CreatedAt, s.ClosedAt, s.RequestedSize, s.DrawnSize, s.EligibleVideos, s.EligibleChannels, answered,
        s.ClosedAt is null ? null : s.Gate);
}
