using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Labelling;

/// <summary>Records or changes the owner's answer to one item while the sample is open. The format must be one the
/// version's prompt listed, or "none". An item whose title is gone, changed or whose video was deleted can't be
/// answered: an unanswered one is marked dropped with its reason, and an answer
/// already given stands but can no longer change.</summary>
public static class AnswerLabelCheckItem
{
    public sealed record Command(Guid SampleId, int Position, string FormatKey, StoryType StoryType) : IRequest<Result>;

    public sealed class Validator : AbstractValidator<Command>
    {
        public Validator()
        {
            RuleFor(x => x.Position).GreaterThan(0);
            RuleFor(x => x.FormatKey).NotEmpty().MaximumLength(64);
            RuleFor(x => x.StoryType).IsInEnum();
        }
    }

    public sealed class Handler(IAppDbContext db, IFormatPredictorSettingsReader settingsReader) : IRequestHandler<Command, Result>
    {
        public async Task<Result> Handle(Command request, CancellationToken ct)
        {
            var sample = await db.LabelCheckSamples.AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.SampleId, ct);
            if (sample is null)
            {
                return Result.NotFound("No such hand-check sample.");
            }

            if (sample.ClosedAt is not null)
            {
                return Result.Conflict("This hand-check is closed; answers can't change.");
            }

            var state = (await LabelCheckItemState.LoadAsync(db, sample.Id, ct)).SingleOrDefault(st => st.Item.Position == request.Position);
            if (state is null)
            {
                return Result.NotFound("No such item in this sample.");
            }

            var now = settingsReader.Read().Now;
            if ((state.Item.DropReason ?? state.WhyUnanswerable) is { } why)
            {
                await DropIfUnansweredAsync(state, why, now, ct);
                return Result.Conflict($"This item can't be answered: {why}.");
            }

            var formats = await LabelCheckSamples.FormatsOfVersionAsync(db, sample, ct);
            var isNone = string.Equals(request.FormatKey, VideoLabelPrompt.NoneKey, StringComparison.OrdinalIgnoreCase);
            var format = formats.FirstOrDefault(f => string.Equals(f.Key, request.FormatKey, StringComparison.OrdinalIgnoreCase));
            if (!isNone && format is null)
            {
                return Result.ValidationFailure([$"'{request.FormatKey}' is not one of this version's formats."]);
            }

            var item = state.Item;
            (item.OwnerFormatDefinitionId, item.OwnerIsNoneOfThese, item.OwnerStoryType, item.AnsweredAt) =
                (isNone ? null : format!.Id, isNone, request.StoryType, now);
            await db.SaveChangesAsync(ct);
            return Result.Success();
        }

        // An answer given while the title was visible stands, but can no longer change. An unanswered item is dropped.
        private async Task DropIfUnansweredAsync(LabelCheckItemState state, LabelCheckDropReason why, DateTimeOffset now,
            CancellationToken ct)
        {
            if (state.IsAnswered || state.Item.DroppedAt is not null)
            {
                return;
            }

            (state.Item.DroppedAt, state.Item.DropReason) = (now, why);
            await db.SaveChangesAsync(ct);
        }
    }
}
