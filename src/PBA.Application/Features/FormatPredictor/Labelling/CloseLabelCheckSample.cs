using MediatR;
using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Domain.Common;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Labelling;

/// <summary>Closes a hand-check and freezes its result. Refused while any item the owner can still answer is
/// unanswered. Items that can no longer be answered are marked dropped and excluded. A real-data gate (Passed or
/// Failed) is written to the labeller version's record; fixture checks and too-few-answer closes never are.</summary>
public static class CloseLabelCheckSample
{
    public sealed record Command(Guid SampleId) : IRequest<Result<LabelCheckSampleDto>>;

    public sealed class Handler(IAppDbContext db, IFormatPredictorSettingsReader settingsReader)
        : IRequestHandler<Command, Result<LabelCheckSampleDto>>
    {
        public async Task<Result<LabelCheckSampleDto>> Handle(Command request, CancellationToken ct)
        {
            var sample = await db.LabelCheckSamples.SingleOrDefaultAsync(x => x.Id == request.SampleId, ct);
            if (sample is null)
            {
                return Result<LabelCheckSampleDto>.NotFound("No such hand-check sample.");
            }

            if (sample.ClosedAt is not null)
            {
                return Result<LabelCheckSampleDto>.Conflict("This hand-check is already closed.");
            }

            var states = await LabelCheckItemState.LoadAsync(db, sample.Id, ct);
            var waiting = states.Count(st => !st.IsAnswered && st.Item.DroppedAt is null && st.WhyUnanswerable is null);
            if (waiting > 0)
            {
                return Result<LabelCheckSampleDto>.Conflict($"{waiting} item(s) still need an answer.");
            }

            var now = settingsReader.Read().Now;
            foreach (var st in states.Where(st => !st.IsAnswered && st.Item.DroppedAt is null))
            {
                (st.Item.DroppedAt, st.Item.DropReason) = (now, st.WhyUnanswerable);
            }

            var answered = states.Where(st => st.IsAnswered).Select(st => st.Item).ToList();
            var format = answered.Count(LabelCheckScoring.FormatAgrees);
            var story = answered.Count(LabelCheckScoring.StoryAgrees);
            var gate = LabelAgreement.Gate(sample.Source == DataSource.Fixture, sample.RequestedSize, answered.Count, format, story);
            (sample.ClosedAt, sample.Answered, sample.Excluded, sample.FormatAgreements, sample.StoryAgreements) =
                (now, answered.Count, states.Count - answered.Count, format, story);
            (sample.BothAgreements, sample.Gate) =
                (answered.Count(i => LabelCheckScoring.FormatAgrees(i) && LabelCheckScoring.StoryAgrees(i)), gate);
            await RecordGateAsync(sample.Source, sample.LabellerVersion, sample.Id, gate, now, ct);
            await db.SaveChangesAsync(ct);
            return Result<LabelCheckSampleDto>.Success(LabelCheckSamples.ToDto(sample, answered.Count));
        }

        // Only a real-data verdict says anything about the labels; an InsufficientAnswers close leaves room to redraw.
        private async Task RecordGateAsync(DataSource source, string version, Guid sampleId, LabelCheckGate gate,
            DateTimeOffset now, CancellationToken ct)
        {
            if (gate is not (LabelCheckGate.Passed or LabelCheckGate.Failed))
            {
                return;
            }

            var record = await db.LabellerVersionRecords.SingleAsync(r => r.Source == source && r.LabellerVersion == version, ct);
            (record.CheckGate, record.CheckClosedAt, record.CheckSampleId) = (gate, now, sampleId);
        }
    }
}
