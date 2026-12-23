using MediatR;
using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Domain.Common;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Labelling;

/// <summary>A hand-check's result. While the sample is open only progress is shown, so the owner can't see how the
/// LLM is doing before answering. After close: each field's agreement with its 90% range, what was excluded and why,
/// the gate, and every disagreement. Reads only.</summary>
public static class GetLabelCheckResult
{
    public const string RangeNote = "Each range is a 90% interval: the real agreement rate is probably inside it. "
        + "It assumes the items are independent, which drawing one video per channel makes closer to true. "
        + "Fewer answers make it wider.";

    public sealed record Query(Guid SampleId) : IRequest<Result<LabelCheckResultDto>>;

    public sealed class Handler(IAppDbContext db) : IRequestHandler<Query, Result<LabelCheckResultDto>>
    {
        public async Task<Result<LabelCheckResultDto>> Handle(Query request, CancellationToken ct)
        {
            var sample = await db.LabelCheckSamples.AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.SampleId, ct);
            if (sample is null)
            {
                return Result<LabelCheckResultDto>.NotFound("No such hand-check sample.");
            }

            var states = await LabelCheckItemState.LoadAsync(db, sample.Id, ct);
            var answered = states.Count(st => st.IsAnswered);
            var fixture = sample.Source == DataSource.Fixture;
            if (sample.ClosedAt is null)
            {
                return Result<LabelCheckResultDto>.Success(new LabelCheckResultDto(sample.Id, false, fixture, states.Count,
                    answered, null, null, null, null, new Dictionary<string, int>(), null, [], RangeNote));
            }

            var formats = await LabelCheckSamples.FormatsOfVersionAsync(db, sample, ct);
            var keyOf = formats.ToDictionary(f => f.Id, f => f.Key);
            var dropped = states.Where(st => st.Item.DropReason is not null)
                .GroupBy(st => st.Item.DropReason!.Value.ToString()).ToDictionary(g => g.Key, g => g.Count());
            var disagreements = states.Where(st => st.IsAnswered
                    && !(LabelCheckScoring.FormatAgrees(st.Item) && LabelCheckScoring.StoryAgrees(st.Item)))
                .Select(st => Disagreement(st, keyOf)).ToList();
            return Result<LabelCheckResultDto>.Success(new LabelCheckResultDto(sample.Id, true, fixture, states.Count,
                sample.Answered ?? answered, Agreement(sample.FormatAgreements, sample.Answered),
                Agreement(sample.StoryAgreements, sample.Answered), sample.BothAgreements, sample.Excluded, dropped,
                sample.Gate, disagreements, RangeNote));
        }

        private static AgreementDto? Agreement(int? agreements, int? answered) =>
            agreements is { } a && answered is { } n && LabelAgreement.Rate(a, n) is { } r
                ? new AgreementDto(a, n, r.Point, r.Low, r.High)
                : null;

        private static LabelCheckDisagreementDto Disagreement(LabelCheckItemState st, IReadOnlyDictionary<Guid, string> keyOf)
        {
            var i = st.Item;
            var llmKey = i.LlmFailed ? string.Empty : KeyOf(i.LlmIsNoneOfThese, i.LlmFormatDefinitionId, keyOf);
            return new LabelCheckDisagreementDto(i.Position, st.Text?.Title, llmKey, i.LlmFailed ? null : i.LlmStoryType,
                i.LlmFailed, KeyOf(i.OwnerIsNoneOfThese, i.OwnerFormatDefinitionId, keyOf), i.OwnerStoryType,
                LabelCheckScoring.FormatAgrees(i), LabelCheckScoring.StoryAgrees(i));
        }

        private static string KeyOf(bool none, Guid? id, IReadOnlyDictionary<Guid, string> keyOf) =>
            none ? VideoLabelPrompt.NoneKey : id is { } g && keyOf.TryGetValue(g, out var k) ? k : string.Empty;
    }
}
