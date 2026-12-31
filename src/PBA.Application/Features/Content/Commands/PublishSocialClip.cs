using MediatR;
using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Application.Common.Models;
using PBA.Application.Features.ContentStudio;
using PBA.Domain.Common;
using PBA.Domain.Enums;
using PBA.Domain.Entities;
using ContentEntity = PBA.Domain.Entities.Content;

namespace PBA.Application.Features.Content.Commands;

/// <summary>
/// Publishes a video clip that was written, reviewed and approved OUTSIDE PBA — ai-video-producer
/// renders the clip and owns its caption. The normal idea → draft → review → approve flow has
/// already happened upstream, so this walks a fresh Content record straight to Approved rather
/// than opening general ad-hoc content creation on the external API.
///
/// The caption becomes the body with NO tags. That is deliberate: TikTokFormatter appends
/// Content.Tags as hashtags, and these captions already carry their own — empty tags is what
/// makes the caption publish verbatim.
/// </summary>
public static class PublishSocialClip
{
    /// <summary>
    /// <paramref name="ScheduledAt"/> asks the platform to hold the post until then, rather than
    /// PBA holding it — the connector decides. For TikTok, BufferConnector turns it into
    /// mode:customScheduled and Buffer fires the post itself, which is the point: no machine here
    /// has to be awake at the slot. For a platform that cannot schedule, PBA holds the clip and posts
    /// it at the slot. Each platform is handed the clip on its own terms, whatever the others need.
    /// Past timestamps are dropped (see the handler), so a late caller still posts.
    /// </summary>
    /// <param name="Tags">
    /// Keywords for platforms that have a real tags field — YouTube does, and uses them for
    /// discovery. Empty for the caption-based lanes, and that emptiness is load-bearing there:
    /// TikTokFormatter appends tags as hashtags, so a caption that already carries its own would
    /// get a second set stapled on.
    /// </param>
    public record Command(
        string Title,
        string Caption,
        MediaAttachment Media,
        IReadOnlyList<Platform>? TargetPlatforms = null,
        DateTimeOffset? ScheduledAt = null,
        int? CoverFrameOffsetMs = null,
        IReadOnlyList<string>? Tags = null) : IRequest<Result<PublishResult>>;

    internal sealed class Handler(
        IAppDbContext db,
        IContentPublisher publisher,
        IHandoverPlanner planner,
        IContentScheduler scheduler)
        : IRequestHandler<Command, Result<PublishResult>>
    {
        public async Task<Result<PublishResult>> Handle(Command request, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(request.Caption))
                return Result<PublishResult>.ValidationFailure(["Caption is required."]);

            if (!request.Media.IsVideo)
                return Result<PublishResult>.ValidationFailure(
                    ["A social clip must be a video (mp4/mov)."]);

            if (request.CoverFrameOffsetMs is < 0)
                return Result<PublishResult>.ValidationFailure(
                    ["coverFrameOffsetMs cannot be negative."]);

            // Distinct because each platform of a scheduled clip gets its own record, so one named twice
            // would be posted twice.
            IReadOnlyList<Platform> platforms = request.TargetPlatforms is { Count: > 0 }
                ? [.. request.TargetPlatforms.Distinct()]
                : [Platform.TikTok];

            // A slot that has already passed becomes an immediate post, matching what a late drip
            // run did before: a past dueAt is not something we have verified the platform accepts.
            //
            // ToUniversalTime is required, not tidiness. Npgsql writes DateTimeOffset to timestamptz
            // and REJECTS any non-zero offset outright, so a caller sending -04:00 — which every
            // America/New_York campaign queue does — fails the insert with a 500 that says nothing
            // about scheduling. The in-memory provider the tests use does not enforce this.
            return request.ScheduledAt is { } at && at > DateTimeOffset.UtcNow
                ? await ScheduleAsync(request, platforms, at.ToUniversalTime(), ct)
                : await PublishAsync(request, platforms, slot: null, ct);
        }

        /// <summary>
        /// WHEN the clip goes to the platform is a separate question from when the post appears, and
        /// only the connector knows the answer. Buffer takes a TikTok post now and holds it. Meta cannot
        /// schedule, so PBA holds the clip until the moment itself. YouTube schedules the release but
        /// rations uploads, so PBA holds the clip and hands it over early, on a day with quota left.
        ///
        /// So a clip for several platforms becomes one record per platform, each with its own
        /// hand-over. A shared record has a single hand-over time, and whichever platform set it took
        /// the others along: Instagram went public the day YouTube was handed the file.
        /// </summary>
        private async Task<Result<PublishResult>> ScheduleAsync(
            Command request, IReadOnlyList<Platform> platforms, DateTimeOffset slot, CancellationToken ct)
        {
            // Every platform is planned before any is given the clip. A caller re-sends a refused
            // request whole, so a refusal must leave nothing behind.
            var plans = new List<(Platform Platform, HandoverPlan Plan)>();
            foreach (var platform in platforms)
            {
                var plan = await planner.PlanAsync(platform, slot, ct);
                if (plan.Refusal is not null)
                    return Result<PublishResult>.ValidationFailure([plan.Refusal]);

                plans.Add((platform, plan));
            }

            // Uploads first, bookings after. An upload can outlast the web proxy's timeout, and a caller
            // that hears nothing re-sends the clip: a booking already made would then post twice.
            var ordered = plans.OrderBy(p => p.Plan.PbaHolds).ToList();

            // While nothing has gone out, a failure fails the request and leaves nothing behind.
            var first = await HandOverAsync(request, ordered[0].Platform, ordered[0].Plan, slot, ct);
            if (!first.IsSuccess)
                return first;

            var outcomes = new List<PlatformPublishOutcome>
            {
                new(ordered[0].Platform, true, first.Value!.PrimaryUrl, null)
            };
            foreach (var (platform, plan) in ordered.Skip(1))
                outcomes.Add(await HandOverToLaterPlatformAsync(request, platform, plan, slot, ct));

            // The answer keeps the caller's order: its first platform is the primary one.
            var primary = outcomes.Single(o => o.Platform == platforms[0]);
            return Result<PublishResult>.Success(new PublishResult(
                primary.Success, primary.Url, [.. outcomes.Where(o => o != primary)]));
        }

        /// <summary>
        /// By now one platform has the clip, so a failure here is reported beside that success. Failing
        /// the request would have the caller send the clip to that platform again.
        /// </summary>
        private async Task<PlatformPublishOutcome> HandOverToLaterPlatformAsync(
            Command request, Platform platform, HandoverPlan plan, DateTimeOffset slot, CancellationToken ct)
        {
            try
            {
                var result = await HandOverAsync(request, platform, plan, slot, ct);
                return new PlatformPublishOutcome(platform, result.IsSuccess, result.Value?.PrimaryUrl,
                    result.IsSuccess ? null : string.Join(" ", result.Errors));
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                return new PlatformPublishOutcome(platform, false, null, ex.Message);
            }
        }

        // An earlier platform's upload can outlast a near slot, and a slot already past means post now.
        private Task<Result<PublishResult>> HandOverAsync(
            Command request, Platform platform, HandoverPlan plan, DateTimeOffset slot, CancellationToken ct) =>
            plan.PbaHolds && slot > DateTimeOffset.UtcNow
                ? HoldAsync(request, platform, slot, plan.HandoverAt!.Value, ct)
                : PublishAsync(request, [platform], slot, ct);

        /// <summary>
        /// The bytes arrive with this request and are gone by the time the hand-over comes round, so PBA
        /// has to keep them. It keeps them HERE, beside the record, rather than on public media storage.
        ///
        /// That is the whole point of this shape. Public storage is reaped on a short lifecycle rule,
        /// because everything there exists only so a platform can fetch it. Putting a held clip there at
        /// request time meant the wait raced that rule, and how far ahead a campaign could be booked was
        /// decided by a storage setting instead of by anything about the platform — a two-week TikTok
        /// queue was refused at the far end for a reason that had nothing to do with TikTok. Held beside
        /// the record, the clip lives exactly as long as the record does, and the public copy is made at
        /// hand-over, when the reaping window only has to cover the platform reading it.
        /// </summary>
        private async Task<Result<PublishResult>> HoldAsync(
            Command request, Platform platform, DateTimeOffset slot, DateTimeOffset handoverAt, CancellationToken ct)
        {
            var content = CreateContent(request, [platform]);
            if (!await TryFireAsync(content, ContentTrigger.StartDraft, ContentTrigger.Approve))
                return Result<PublishResult>.Fail("Could not move the clip to Approved.");

            // AFTER the transitions above, never in the initializer: entering Draft nulls ScheduledAt.
            content.ScheduledAt = slot;
            content.HandoverAt = handoverAt;

            if (!await TryFireAsync(content, ContentTrigger.Schedule))
                return Result<PublishResult>.Fail("Could not move the clip to Scheduled.");

            var held = new HeldMedia
            {
                ContentId = content.Id,
                FileName = request.Media.FileName,
                ContentType = request.Media.ContentType,
                Data = request.Media.Data
            };
            db.Contents.Add(content);
            db.HeldMedia.Add(held);

            try
            {
                // One transaction, so there is no moment where a scheduled clip exists without the
                // video it will need, or bytes sit held for a record that was never written.
                await db.SaveChangesAsync(ct);

                content.HangfireJobId = scheduler.SchedulePublish(content.Id, handoverAt);
                await db.SaveChangesAsync(ct);
            }
            catch
            {
                // The caller is about to hear that this failed. Left in place, the record would still be
                // posted by its job or the restart sweep, or be written by the next platform's save. A job
                // that finds no record does nothing.
                db.HeldMedia.Remove(held);
                db.Contents.Remove(content);
                await db.SaveChangesAsync(CancellationToken.None);
                throw;
            }

            return Result<PublishResult>.Success(new PublishResult(true, null, []));
        }

        /// <summary>
        /// Gives the clip to the platforms during this request. With a slot, the platform holds the post
        /// until then; without one, it goes public now.
        /// </summary>
        private async Task<Result<PublishResult>> PublishAsync(
            Command request, IReadOnlyList<Platform> platforms, DateTimeOffset? slot, CancellationToken ct)
        {
            var content = CreateContent(request, platforms);
            if (!await TryFireAsync(content, ContentTrigger.StartDraft, ContentTrigger.Approve))
                return Result<PublishResult>.Fail("Could not move the clip to Approved.");

            // AFTER the transitions, never in the initializer: entering Draft nulls ScheduledAt.
            //
            // The record deliberately stays Approved rather than moving to Scheduled. Scheduled
            // means "PBA will publish this later", and ScheduledPublishReconciler sweeps exactly
            // that set on startup — the platform would fire the post and PBA would fire it again.
            // Here the hand-off has already happened and the platform owns the timing.
            content.ScheduledAt = slot;

            db.Contents.Add(content);
            await db.SaveChangesAsync(ct);

            var result = await publisher.PublishAsync(content.Id, platforms, request.Media, ct);
            if (result.PrimarySuccess)
                return Result<PublishResult>.Success(result);

            // PublishResult drops the connector's message, but ContentPublisher persists it on the
            // platform-publish row. Read it back: a caller that only hears "publish failed" cannot
            // tell a disconnected channel from a rejected file, and guesses instead of fixing.
            var reason = await db.ContentPlatformPublishes
                .Where(p => p.ContentId == content.Id && p.Platform == platforms[0])
                .OrderByDescending(p => p.PublishedAt)
                .Select(p => p.ErrorMessage)
                .FirstOrDefaultAsync(ct);

            return Result<PublishResult>.Fail(
                $"Publish to {platforms[0]} failed: {reason ?? "no reason recorded by the connector."}");
        }

        private static ContentEntity CreateContent(Command request, IReadOnlyList<Platform> platforms) => new()
        {
            Title = string.IsNullOrWhiteSpace(request.Title) ? "Social clip" : request.Title,
            Body = request.Caption,
            ContentType = ContentType.SocialClip,
            PrimaryPlatform = platforms[0],
            TargetPlatforms = [.. platforms],
            Tags = request.Tags is { Count: > 0 } tags ? [.. tags] : [],
            CoverFrameOffsetMs = request.CoverFrameOffsetMs
        };

        /// <summary>
        /// Walks the real state machine rather than assigning Status directly: Approve is only legal
        /// from Draft and only with a non-empty body, and that guard is worth keeping.
        /// </summary>
        private static async Task<bool> TryFireAsync(ContentEntity content, params ContentTrigger[] triggers)
        {
            var machine = ContentStateMachine.Create(content);
            try
            {
                foreach (var trigger in triggers)
                    await machine.FireAsync(trigger);

                return true;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }
    }
}
