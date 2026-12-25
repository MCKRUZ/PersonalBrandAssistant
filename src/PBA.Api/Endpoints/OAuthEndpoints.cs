using System.Security;
using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Application.Common.Models;
using PBA.Domain.Enums;

namespace PBA.Api.Endpoints;

public static class OAuthEndpoints
{
    private static readonly HashSet<Platform> OAuthPlatforms =
        [Platform.LinkedIn, Platform.Twitter, Platform.YouTube, Platform.Instagram, Platform.TikTok];

    // Analytics credentials are only meaningful for platforms with an analytics provider. Restricting the
    // Analytics purpose to these keeps every publishing-side Platform-only credential lookup unambiguous
    // (a publishing platform can only ever have a Publishing credential).
    private static readonly HashSet<Platform> AnalyticsPlatforms =
        [Platform.YouTube, Platform.Instagram, Platform.TikTok];

    public static void MapOAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/auth").WithTags("OAuth");

        group.MapGet("/{platform}/authorize", async (
            string platform,
            string? purpose,
            IOAuthService oauthService,
            CancellationToken ct) =>
        {
            if (!Enum.TryParse<Platform>(platform, ignoreCase: true, out var p))
                return Results.BadRequest("Invalid platform");

            if (!OAuthPlatforms.Contains(p))
                return Results.BadRequest($"{p} does not support OAuth. Use credential storage instead.");

            if (!TryParsePurpose(purpose, out var credentialPurpose))
                return Results.BadRequest($"Invalid purpose '{purpose}'. Use 'publishing' or 'analytics'.");

            if (credentialPurpose == CredentialPurpose.Analytics && !AnalyticsPlatforms.Contains(p))
                return Results.BadRequest($"{p} does not support analytics OAuth.");

            var authUrl = await oauthService.GetAuthorizationUrlAsync(p, credentialPurpose, ct);
            return Results.Redirect(authUrl);
        });

        group.MapGet("/{platform}/callback", async (
            string platform,
            string code,
            string state,
            IOAuthService oauthService,
            ILoggerFactory loggerFactory,
            CancellationToken ct) =>
        {
            if (!Enum.TryParse<Platform>(platform, ignoreCase: true, out var p))
                return Results.BadRequest("Invalid platform");

            var logger = loggerFactory.CreateLogger("OAuthEndpoints");

            try
            {
                await oauthService.ExchangeCodeAsync(p, code, state, ct);
                return Results.Redirect($"/settings/platforms?connected={p}");
            }
            catch (SecurityException)
            {
                return Results.Forbid();
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "OAuth callback failed for {Platform}", p);
                return Results.Redirect($"/settings/platforms?error=auth_failed");
            }
        });

        group.MapGet("/{platform}/status", async (
            string platform,
            IAppDbContext db,
            CancellationToken ct) =>
        {
            if (!Enum.TryParse<Platform>(platform, ignoreCase: true, out var p))
                return Results.BadRequest("Invalid platform");

            var credential = await db.PlatformCredentials
                .FirstOrDefaultAsync(c => c.Platform == p && c.IsActive, ct);

            // Any stored row, whatever its state, is something the owner can still disconnect and delete.
            var hasStoredCredential = credential is not null ||
                await db.PlatformCredentials.AnyAsync(c => c.Platform == p, ct);

            // Set only while every stored YouTube token has stopped refreshing (Developer Policies III.D.2):
            // the date PBA deletes the YouTube data unless the owner reconnects first.
            var deletionDueAt = p == Platform.YouTube
                ? YouTubeConsentRules.DeletionDueAt(await db.PlatformCredentials
                    .Where(c => c.Platform == p)
                    .Select(c => c.RefreshFailedSince)
                    .ToListAsync(ct))
                : null;
            var uploads = p == Platform.YouTube ? await YouTubeUploadsStateAsync(db, ct) : null;

            if (credential is null)
                return Results.Ok(new { status = "NotConfigured", hasStoredCredential, deletionDueAt, uploads });

            if (credential.AccessTokenExpiresAt.HasValue &&
                credential.AccessTokenExpiresAt.Value < DateTimeOffset.UtcNow)
                return Results.Ok(new { status = "Expired", hasStoredCredential, deletionDueAt, uploads });

            return Results.Ok(new
            {
                status = "Connected",
                expiresAt = credential.AccessTokenExpiresAt,
                hasStoredCredential,
                deletionDueAt,
                uploads
            });
        });

        group.MapDelete("/{platform}", async (
            string platform,
            IAppDbContext db,
            IYouTubeDisconnector youTubeDisconnector,
            CancellationToken ct) =>
        {
            if (!Enum.TryParse<Platform>(platform, ignoreCase: true, out var p))
                return Results.BadRequest("Invalid platform");

            // YouTube API Services policy III.D.2 (in-app revoke option): revoke with Google, then delete the stored data.
            if (p == Platform.YouTube)
            {
                var disconnect = await youTubeDisconnector.DisconnectAsync(ct);
                return disconnect.IsSuccess
                    ? Results.Ok(disconnect.Value)
                    : Results.Problem(detail: string.Join(" ", disconnect.Errors), statusCode: StatusCodes.Status502BadGateway);
            }

            var credential = await db.PlatformCredentials
                .FirstOrDefaultAsync(c => c.Platform == p, ct);

            if (credential is null)
                return Results.NotFound();

            db.PlatformCredentials.Remove(credential);
            await db.SaveChangesAsync(ct);
            return Results.Ok();
        });
    }

    // Absent/empty -> Publishing (the pre-analytics default). Only the literal "publishing"/"analytics"
    // (any case) are accepted; anything else — including numeric strings — is rejected so a typo never
    // silently stores a Publishing credential.
    // Uploads have their own YouTube consent, separate from statistics. A switched-off row, or one whose token
    // has stopped refreshing, can only be fixed by connecting uploads again.
    private static async Task<string> YouTubeUploadsStateAsync(IAppDbContext db, CancellationToken ct)
    {
        var uploads = await db.PlatformCredentials
            .Where(c => c.Platform == Platform.YouTube && c.Purpose == CredentialPurpose.Publishing)
            .OrderByDescending(c => c.IsActive)
            .Select(c => new { c.IsActive, c.RefreshFailedSince })
            .FirstOrDefaultAsync(ct);

        if (uploads is null)
            return "NotConnected";
        return uploads.IsActive && uploads.RefreshFailedSince is null ? "Connected" : "NeedsReconnect";
    }

    private static bool TryParsePurpose(string? purpose, out CredentialPurpose result)
    {
        result = CredentialPurpose.Publishing;
        if (string.IsNullOrWhiteSpace(purpose))
            return true;

        switch (purpose.ToLowerInvariant())
        {
            case "publishing":
                result = CredentialPurpose.Publishing;
                return true;
            case "analytics":
                result = CredentialPurpose.Analytics;
                return true;
            default:
                return false;
        }
    }
}
