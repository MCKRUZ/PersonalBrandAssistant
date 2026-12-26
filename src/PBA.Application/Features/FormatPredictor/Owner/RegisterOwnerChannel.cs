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
/// Registers one of the owner's own channels and locks its predictions (slice 8 plan, 4.1, Q42). The odds are read
/// first, so a refused format spends no quota; then the channel is read through the gated, metered client and must have
/// no public upload, by its video count and by its uploads list. The channel, its metadata and its predictions are then
/// saved together. A channel already held in any form, study or owner, is refused. The channel ID is never logged.
/// </summary>
public static class RegisterOwnerChannel
{
    public const int FixturePrefixLength = 8;

    public sealed record Command(string ChannelId, Guid FormatId, OwnerPlannedLength PlannedLength)
        : IRequest<Result<OwnerChannelDto>>;

    public sealed class Validator : AbstractValidator<Command>
    {
        public Validator()
        {
            RuleFor(x => x.ChannelId).NotEmpty().MaximumLength(64).Matches("^[A-Za-z0-9_-]+$");
            RuleFor(x => x.FormatId).NotEmpty();
            RuleFor(x => x.PlannedLength).IsInEnum();
        }
    }

    public sealed class Handler(IAppDbContext db, IFormatPredictorSettingsReader settingsReader, IPublicChannelDataSource client)
        : IRequestHandler<Command, Result<OwnerChannelDto>>
    {
        public async Task<Result<OwnerChannelDto>> Handle(Command request, CancellationToken ct)
        {
            var s = settingsReader.Read();
            var source = (DataSource)s.Source;
            var ownerSource = source.OwnerSourceFor();
            var id = request.ChannelId.Trim();
            if (source.IsFixture() != id.StartsWith("FIXTURE_", StringComparison.Ordinal))
            {
                return Result<OwnerChannelDto>.ValidationFailure([source.IsFixture()
                    ? "The app is on synthetic data, so only FIXTURE_ channel IDs can be registered."
                    : "A FIXTURE_ channel ID can't be registered on real data."]);
            }

            // The same three conditions the gated data source checks; refused here so the reason is the real one.
            if (!source.IsFixture() && !(s.Enabled && s.DerivedMetricsApproved && s.HasApprovalReference))
            {
                return Result<OwnerChannelDto>.ValidationFailure([OwnerWording.NotApproved]);
            }

            if (await HeldAsync(id, ct) is { } held)
            {
                return held;
            }

            var rowId = Guid.NewGuid();
            var odds = await OwnerOdds.ComputeAsync(db, s, rowId, request.FormatId, request.PlannedLength, s.Now, ct);
            if (!odds.IsSuccess)
            {
                return Result<OwnerChannelDto>.ValidationFailure(odds.Errors);
            }

            var checkedChannel = await NoUploadsYetAsync(id, ct);
            if (!checkedChannel.IsSuccess)
            {
                return checkedChannel.FailureType == ResultFailureType.Conflict
                    ? Result<OwnerChannelDto>.Conflict(checkedChannel.Errors[0])
                    : Result<OwnerChannelDto>.ValidationFailure(checkedChannel.Errors);
            }

            var found = checkedChannel.Value!;
            // Age 0 is the study's own rule, not a placeholder: age counts from the first upload (or from first sight
            // when there is none, EnrolmentRules.EvaluateHistory), and a registered channel has no upload yet.
            db.CohortChannels.Add(new CohortChannel
            {
                Id = rowId, ChannelId = id, StratumFormatId = request.FormatId, Status = CohortStatus.Enrolled, FirstFoundAt = s.Now,
                EnrolledAt = s.Now, LastConfirmedAt = s.Now, AgeAtEnrolmentDays = 0, UploadsSeenAtEnrolment = 0,
                UploadsPerWeekAtEnrolment = 0, Source = ownerSource,
            });
            db.CohortChannelMetadata.Add(new CohortChannelMetadata
            {
                CohortChannelId = rowId, AccountCreatedAt = found.AccountCreatedAt, UploadsPlaylistId = found.UploadsPlaylistId,
                RefreshedAt = s.Now, Source = ownerSource,
            });
            db.OwnerPredictions.AddRange(odds.Value!);
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                // Discovery (or a second request) took the channel ID between the check and the save; the unique index
                // refused it. Any other refusal is not a conflict and is rethrown.
                if (await HeldAsync(id, ct) is { } taken)
                {
                    return taken;
                }

                throw;
            }

            return await GetOwnerChannels.ReadOneAsync(db, s, rowId, ct)
                ?? throw new InvalidOperationException("The channel just registered could not be read back.");
        }

        private async Task<Result<OwnerChannelDto>?> HeldAsync(string id, CancellationToken ct) =>
            await db.CohortChannels.AsNoTracking().Where(c => c.ChannelId == id).Select(c => (DataSource?)c.Source)
                .FirstOrDefaultAsync(ct) is { } held
                ? Result<OwnerChannelDto>.Conflict(held.IsOwner() ? OwnerWording.AlreadyRegistered : OwnerWording.InStudy)
                : null;

        // One channels.list unit and one uploads-list unit. Fails closed: any error, or a missing uploads list, refuses.
        private async Task<Result<ChannelFacts>> NoUploadsYetAsync(string id, CancellationToken ct)
        {
            var channels = await client.GetChannelsAsync([id], ct);
            if (!channels.IsSuccess)
            {
                return Result<ChannelFacts>.ValidationFailure([Refusal(channels)]);
            }

            if (channels.Value!.FirstOrDefault(c => c.ChannelId == id) is not { } found)
            {
                return Result<ChannelFacts>.ValidationFailure([OwnerWording.NotFound]);
            }

            if (string.IsNullOrWhiteSpace(found.UploadsPlaylistId))
            {
                return Result<ChannelFacts>.ValidationFailure([OwnerWording.NoUploadsList]);
            }

            if (found.VideoCount > 0)
            {
                return Result<ChannelFacts>.Conflict(OwnerWording.HasPosted);
            }

            // An empty uploads list may come back as "not found" (plan 4.2); either way it has no video.
            var uploads = await client.GetUploadsPageAsync(found.UploadsPlaylistId, null, ct);
            if (!uploads.IsSuccess && PublicChannelErrorCodes.CodeOf(uploads) != PublicChannelErrorCodes.NotFound)
            {
                return Result<ChannelFacts>.ValidationFailure([Refusal(uploads)]);
            }

            return uploads.IsSuccess && uploads.Value!.Items.Count > 0 ? Result<ChannelFacts>.Conflict(OwnerWording.HasPosted) : found;
        }

        private static string Refusal(Result failed) => PublicChannelErrorCodes.CodeOf(failed) switch
        {
            PublicChannelErrorCodes.NotApproved => OwnerWording.NotApproved,
            PublicChannelErrorCodes.NotFound => OwnerWording.NotFound,
            var code => $"YouTube couldn't be read just now ({code}). Nothing was saved; try again later.",
        };
    }
}
