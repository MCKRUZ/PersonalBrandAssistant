using MediatR;
using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Domain.Common;

namespace PBA.Application.Features.FormatPredictor.Labelling;

/// <summary>Every hand-check sample, newest first, with how many items are answered. Reads only.</summary>
public static class ListLabelCheckSamples
{
    public sealed record Query : IRequest<Result<IReadOnlyList<LabelCheckSampleDto>>>;

    public sealed class Handler(IAppDbContext db) : IRequestHandler<Query, Result<IReadOnlyList<LabelCheckSampleDto>>>
    {
        public async Task<Result<IReadOnlyList<LabelCheckSampleDto>>> Handle(Query request, CancellationToken ct)
        {
            var samples = await db.LabelCheckSamples.AsNoTracking().OrderByDescending(s => s.CreatedAt).ToListAsync(ct);
            var ids = samples.Select(s => s.Id).ToList();
            var answered = await db.LabelCheckItems.AsNoTracking().Where(i => ids.Contains(i.SampleId) && i.AnsweredAt != null)
                .GroupBy(i => i.SampleId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
            return Result<IReadOnlyList<LabelCheckSampleDto>>.Success(
                [.. samples.Select(s => LabelCheckSamples.ToDto(s, answered.GetValueOrDefault(s.Id)))]);
        }
    }
}
