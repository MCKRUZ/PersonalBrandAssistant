using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Domain.Common;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Owner;

/// <summary>
/// Adds a dated note to one of the owner's channels (slice 8 plan, Q47), such as "switched to X". A note is shown
/// beside the score and never changes it; the channel is still scored on the format it was registered with. Notes
/// can't be edited or removed.
/// </summary>
public static class AddOwnerChannelNote
{
    public sealed record Command(Guid ChannelId, string Text) : IRequest<Result<OwnerNoteDto>>;

    public sealed class Validator : AbstractValidator<Command>
    {
        public Validator()
        {
            RuleFor(x => x.ChannelId).NotEmpty();
            RuleFor(x => x.Text).NotEmpty().MaximumLength(OwnerChannelNote.MaxLength);
        }
    }

    public sealed class Handler(IAppDbContext db, IFormatPredictorSettingsReader settingsReader)
        : IRequestHandler<Command, Result<OwnerNoteDto>>
    {
        public async Task<Result<OwnerNoteDto>> Handle(Command request, CancellationToken ct)
        {
            var ownerSource = ((DataSource)settingsReader.Read().Source).OwnerSourceFor();
            if (!await db.CohortChannels.AsNoTracking().AnyAsync(c => c.Id == request.ChannelId && c.Source == ownerSource, ct))
            {
                return Result<OwnerNoteDto>.NotFound("No such registered channel.");
            }

            var note = new OwnerChannelNote { CohortChannelId = request.ChannelId, Text = request.Text.Trim(), Source = ownerSource };
            db.OwnerChannelNotes.Add(note);
            await db.SaveChangesAsync(ct);
            var written = await db.OwnerChannelNotes.AsNoTracking().SingleAsync(n => n.Id == note.Id, ct);
            return new OwnerNoteDto(written.Id, written.WrittenAt, written.Text);
        }
    }
}
