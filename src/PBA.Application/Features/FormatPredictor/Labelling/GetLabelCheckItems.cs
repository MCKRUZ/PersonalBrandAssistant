using MediatR;
using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Domain.Common;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Labelling;

/// <summary>A sample's items for the owner to answer, blind: the LLM's answer is never in the reply. Reads only.</summary>
public static class GetLabelCheckItems
{
    public sealed record Query(Guid SampleId) : IRequest<Result<LabelCheckItemsDto>>;

    public sealed class Handler(IAppDbContext db, IFormatPredictorSettingsReader settingsReader)
        : IRequestHandler<Query, Result<LabelCheckItemsDto>>
    {
        public async Task<Result<LabelCheckItemsDto>> Handle(Query request, CancellationToken ct)
        {
            var sample = await db.LabelCheckSamples.AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.SampleId, ct);
            if (sample is null)
            {
                return Result<LabelCheckItemsDto>.NotFound("No such hand-check sample.");
            }

            var keptDays = settingsReader.Read().Labelling.TitleKeptDays;
            var formats = await LabelCheckSamples.FormatsOfVersionAsync(db, sample, ct);
            var keyOf = formats.ToDictionary(f => f.Id, f => f.Key);
            var states = await LabelCheckItemState.LoadAsync(db, sample.Id, ct);
            var items = states.Select(st => ToDto(st, keyOf, keptDays)).ToList();
            return Result<LabelCheckItemsDto>.Success(new LabelCheckItemsDto(sample.Id, sample.LabellerVersion, sample.Source,
                sample.Source == DataSource.Fixture, sample.ClosedAt is not null, items.Count, items.Count(i => i.AnsweredAt is not null),
                items.Count(i => i.Answerable && i.AnsweredAt is null),
                [.. formats.Select(f => new LabelCheckFormatOptionDto(f.Key, f.Name, f.Description))],
                [.. StoryTypeGuide.Entries.Select(e => new LabelCheckStoryTypeOptionDto(e.Type, e.Name, e.Meaning))],
                StoryTypeGuide.PrecedenceRule, items));
        }

        private static LabelCheckItemDto ToDto(LabelCheckItemState st, IReadOnlyDictionary<Guid, string> keyOf, int keptDays)
        {
            var i = st.Item;
            var why = i.DropReason ?? (st.IsAnswered ? null : st.WhyUnanswerable);
            var ownerKey = i.AnsweredAt is null ? null
                : i.OwnerIsNoneOfThese ? VideoLabelPrompt.NoneKey : keyOf.GetValueOrDefault(i.OwnerFormatDefinitionId ?? Guid.Empty);
            return new LabelCheckItemDto(i.Position, st.Text?.Title, st.DurationSeconds, st.Video?.LikelyShort,
                st.Flags?.MadeForKids, st.Flags?.CategoryId, st.Text?.RefreshedAt.AddDays(keptDays),
                why is null && st.WhyUnanswerable is null && i.DroppedAt is null, why, ownerKey, i.OwnerStoryType, i.AnsweredAt);
        }
    }
}
