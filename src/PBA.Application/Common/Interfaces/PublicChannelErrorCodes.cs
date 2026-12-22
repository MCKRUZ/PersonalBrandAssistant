using PBA.Domain.Common;

namespace PBA.Application.Common.Interfaces;

/// <summary>
/// The stable failure codes of <see cref="IPublicChannelDataSource"/> and its wrappers.
/// <see cref="Result"/> has no code field, so a failure carries its code in <c>Errors[0]</c> and an
/// optional detail in <c>Errors[1]</c>. Consumers branch on the code, never on message text.
/// </summary>
public static class PublicChannelErrorCodes
{
    /// <summary>Google's quotaExceeded; closes that bucket for the quota day.</summary>
    public const string QuotaExceeded = "QuotaExceeded";

    /// <summary>rateLimitExceeded / userRateLimitExceeded; the call fails but the bucket stays open.</summary>
    public const string RateLimited = "RateLimited";

    /// <summary>The approval gate refused; the inner source was never called.</summary>
    public const string NotApproved = "NotApproved";

    /// <summary>Our own ceiling refused the reservation; nothing was called.</summary>
    public const string QuotaRefused = "QuotaRefused";

    /// <summary>The collector refuses because retention is stale or failing.</summary>
    public const string RetentionUnhealthy = "RetentionUnhealthy";

    /// <summary>The requested playlist or item does not exist, or no longer does.</summary>
    public const string NotFound = "NotFound";

    /// <summary>Any other upstream failure, including invalid requests.</summary>
    public const string Upstream = "Upstream";

    private static readonly string[] Known =
        [QuotaExceeded, RateLimited, NotApproved, QuotaRefused, RetentionUnhealthy, NotFound, Upstream];

    /// <summary>Builds a failure carrying <paramref name="code"/>; an unknown code throws.</summary>
    public static Result<T> Failure<T>(string code, string? detail = null)
    {
        if (!Known.Contains(code, StringComparer.Ordinal))
        {
            throw new ArgumentException($"Unknown public-channel error code '{code}'.", nameof(code));
        }

        return detail is null ? Result<T>.Fail(code) : Result<T>.Fail(code, detail);
    }

    /// <summary>Null for a success; otherwise the code in <c>Errors[0]</c>.</summary>
    public static string? CodeOf(Result result) =>
        result.IsSuccess || result.Errors.Count == 0 ? null : result.Errors[0];
}
