using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PBA.Application.Common.Interfaces;
using PBA.Application.Common.Models;
using PBA.Domain.Entities;
using PBA.Domain.Enums;

namespace PBA.Infrastructure.Security;

/// <summary>
/// The second half of YouTube API Services Developer Policies III.D.2: consent the owner revokes on Google's
/// own security page. PBA cannot be told about that, so this check tries to refresh every stored YouTube token
/// (both purposes, active or not), records when each first stopped refreshing, and deletes the YouTube data
/// once every token has been failing for <see cref="YouTubeConsentRules.DeleteAfterDays"/> days. A successful
/// refresh, or reconnecting, stops the clock. A refusal from Google, or a token PBA cannot use at all, starts it
/// at once. An answer that is neither yes nor no (a network error, a 5xx, a deleted OAuth client) starts it only
/// once the token has gone <see cref="YouTubeConsentRules.NoClearAnswerDays"/> days without a good refresh, since
/// PBA cannot see a revocation while that lasts.
/// </summary>
public sealed class YouTubeConsentCheck(
    IAppDbContext db,
    IOAuthProvider provider,
    ITokenEncryptor encryptor,
    ILogger<YouTubeConsentCheck> logger)
{
    private enum Probe { Healthy, CannotRefresh, Unknown }

    public async Task<YouTubeConsentCheckResult> RunAsync(DateTimeOffset now, CancellationToken ct)
    {
        var credentials = await db.PlatformCredentials
            .Where(c => c.Platform == Platform.YouTube)
            .ToListAsync(ct);
        if (credentials.Count == 0)
            return new YouTubeConsentCheckResult(0, 0, null, false);

        foreach (var credential in credentials)
            Apply(credential, await ProbeAsync(credential, now, ct), now);
        await db.SaveChangesAsync(ct);

        var markers = credentials.Select(c => c.RefreshFailedSince).ToList();
        var failing = markers.Count(m => m.HasValue);
        var dueAt = YouTubeConsentRules.DeletionDueAt(markers);
        if (dueAt is not null && dueAt <= now)
            dueAt = await DeletionDueAtAsStoredAsync();
        if (dueAt is null || dueAt > now)
        {
            if (dueAt is not null)
                logger.LogWarning("Every stored YouTube token has stopped refreshing; YouTube data will be deleted on {DueAt} unless YouTube is reconnected", dueAt);
            return new YouTubeConsentCheckResult(credentials.Count, failing, dueAt, false);
        }

        // Past the deadline: delete even if this run is being cancelled, so the data never outlives its consent.
        var (snapshots, publishes) = await YouTubeDataEraser.EraseAsync(
            db, credentials, "YouTube access was removed on Google's side");
        logger.LogWarning(
            "YouTube consent lapsed (no token refreshed since {Since}): {Credentials} credentials and {Snapshots} snapshots deleted, {Publishes} publishes cleared",
            markers.Max(), credentials.Count, snapshots, publishes);
        return new YouTubeConsentCheckResult(credentials.Count, failing, null, true);
    }

    // The owner may have reconnected while this run was asking Google, which updates the same rows in place.
    // Deciding from the stored values, not this run's copies, keeps a fresh consent from being deleted.
    // Ignores cancellation like the deletion itself: once a run has decided a deletion is due, a shutdown
    // cannot stop it. A shutdown while the tokens are still being checked only delays the run.
    private async Task<DateTimeOffset?> DeletionDueAtAsStoredAsync() =>
        YouTubeConsentRules.DeletionDueAt(await db.PlatformCredentials
            .AsNoTracking()
            .Where(c => c.Platform == Platform.YouTube)
            .Select(c => c.RefreshFailedSince)
            .ToListAsync(CancellationToken.None));

    private async Task<Probe> ProbeAsync(PlatformCredential credential, DateTimeOffset now, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(credential.EncryptedRefreshToken))
            return Probe.CannotRefresh;

        OAuthRefreshResult refresh;
        try
        {
            refresh = await provider.RefreshAsync(credential, ct);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException)
        {
            // The stored token cannot be decrypted, so it can never be refreshed again.
            logger.LogWarning("Stored YouTube token {Id} cannot be read: {Error}", credential.Id, ex.GetType().Name);
            return Probe.CannotRefresh;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not check YouTube token {Id}; it counts as dead after {Days} days without a good refresh",
                credential.Id, YouTubeConsentRules.NoClearAnswerDays);
            return Probe.Unknown;
        }

        if (!refresh.IsSuccess)
            return refresh.FailureReason == RefreshFailureReason.Revoked ? Probe.CannotRefresh : Probe.Unknown;
        if (string.IsNullOrEmpty(refresh.Tokens?.AccessToken))
            return Probe.Unknown;

        SaveTokens(credential, refresh.Tokens, now);
        return Probe.Healthy;
    }

    private static void Apply(PlatformCredential credential, Probe probe, DateTimeOffset now)
    {
        switch (probe)
        {
            case Probe.Healthy:
                credential.RefreshFailedSince = null;
                break;
            case Probe.CannotRefresh:
                credential.RefreshFailedSince ??= now;
                break;
            // UpdatedAt is the row's last write, never earlier than its last good refresh (this check refreshes
            // a healthy token every 12 hours), so an old one means this token has not worked for that long.
            case Probe.Unknown when credential.UpdatedAt < now.AddDays(-YouTubeConsentRules.NoClearAnswerDays):
                credential.RefreshFailedSince ??= now;
                break;
            case Probe.Unknown:
                break;
        }
    }

    // Same persistence as the other refresh paths. IsActive is left alone: re-enabling a credential that
    // another path switched off is a decision for the owner, made by reconnecting.
    private void SaveTokens(PlatformCredential credential, OAuthTokenResult tokens, DateTimeOffset now)
    {
        credential.EncryptedAccessToken = encryptor.Encrypt(tokens.AccessToken);
        credential.AccessTokenExpiresAt = now.AddSeconds(tokens.ExpiresIn);
        if (tokens.RefreshToken is not null)
            credential.EncryptedRefreshToken = encryptor.Encrypt(tokens.RefreshToken);
        credential.UpdatedAt = now;
    }
}
