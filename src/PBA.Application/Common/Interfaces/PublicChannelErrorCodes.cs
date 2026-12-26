using PBA.Domain.Common;

namespace PBA.Application.Common.Interfaces;

/// <summary>
/// The stable failure codes of <see cref="IPublicChannelDataSource"/> and its wrappers.
/// <see cref="Result"/> has no code field, so a failure carries its code in <c>Errors[0]</c> and an
/// optional detail in <c>Errors[1]</c>. Consumers branch on the code, never on message text.
/// What each code means to the collector is decided once, in <see cref="Classify"/>: the code table of
/// slice 6's plan, section 3. No consumer compares codes for a stop decision itself.
/// </summary>
public static class PublicChannelErrorCodes
{
    /// <summary>The API key is invalid, expired, blocked or its API is off; stops the whole pass.</summary>
    public const string Misconfigured = "Misconfigured";

    /// <summary>Google's quotaExceeded; closes that bucket for the quota day.</summary>
    public const string QuotaExceeded = "QuotaExceeded";

    /// <summary>The approval gate refused; the inner source was never called.</summary>
    public const string NotApproved = "NotApproved";

    /// <summary>A timeout, network error or 5xx, already retried once; the step stops and reruns later.</summary>
    public const string Transient = "Transient";

    /// <summary>rateLimitExceeded / userRateLimitExceeded; the call fails but the bucket stays open.</summary>
    public const string RateLimited = "RateLimited";

    /// <summary>Our own ceiling refused the reservation; nothing was called.</summary>
    public const string QuotaRefused = "QuotaRefused";

    /// <summary>The collector refuses because retention is stale or failing.</summary>
    public const string RetentionUnhealthy = "RetentionUnhealthy";

    /// <summary>The requested playlist or item does not exist, or no longer does.</summary>
    public const string NotFound = "NotFound";

    /// <summary>Any other upstream failure, including invalid requests.</summary>
    public const string Upstream = "Upstream";

    // Ordered by severity, most severe first: a step that records two stop codes takes the earlier one.
    private static readonly string[] Known =
    [
        Misconfigured, QuotaExceeded, NotApproved, Transient, RateLimited, QuotaRefused,
        RetentionUnhealthy, NotFound, Upstream,
    ];

    /// <summary>Every known code, most severe first.</summary>
    public static IReadOnlyList<string> All => Known;

    /// <summary>Builds a failure carrying <paramref name="code"/>; an unknown code throws.</summary>
    public static Result<T> Failure<T>(string code, string? detail = null)
    {
        Require(code);
        return detail is null ? Result<T>.Fail(code) : Result<T>.Fail(code, detail);
    }

    /// <summary>Null for a success; otherwise the code in <c>Errors[0]</c>.</summary>
    public static string? CodeOf(Result result) =>
        result.IsSuccess || result.Errors.Count == 0 ? null : result.Errors[0];

    /// <summary>
    /// What a code means to the collector. Takes a non-null code: callers keep their
    /// <c>CodeOf(...) ?? Upstream</c> fallback for a failure with no code. An unknown code throws.
    /// </summary>
    public static PublicChannelErrorCategory Classify(string code) => code switch
    {
        Misconfigured => PublicChannelErrorCategory.StopPass,
        QuotaExceeded or NotApproved or Transient or RateLimited or QuotaRefused => PublicChannelErrorCategory.StopStep,
        RetentionUnhealthy => PublicChannelErrorCategory.Refuse,
        NotFound => PublicChannelErrorCategory.NotFound,
        Upstream => PublicChannelErrorCategory.RetryThenSplit,
        _ => throw Unknown(code),
    };

    /// <summary>True when the code ends the step's remaining calls (it stops the step or the whole pass).</summary>
    public static bool EndsStep(string? code) =>
        code is not null && Classify(code) is PublicChannelErrorCategory.StopStep or PublicChannelErrorCategory.StopPass;

    /// <summary>True when a step that ended with this code runs again later the same day, within the attempt cap.</summary>
    public static bool Reruns(string code) => code switch
    {
        Misconfigured or Transient or RateLimited => true,
        QuotaExceeded or NotApproved or QuotaRefused or RetentionUnhealthy or NotFound or Upstream => false,
        _ => throw Unknown(code),
    };

    /// <summary>The more severe of two stop codes (the earlier in <see cref="All"/>); null when both are null.</summary>
    public static string? MoreSevere(string? a, string? b)
    {
        if (a is null || b is null)
        {
            return a ?? b;
        }

        Require(a);
        Require(b);
        return Array.IndexOf(Known, a) <= Array.IndexOf(Known, b) ? a : b;
    }

    private static void Require(string code)
    {
        if (!Known.Contains(code, StringComparer.Ordinal))
        {
            throw Unknown(code);
        }
    }

    private static ArgumentException Unknown(string code) =>
        new($"Unknown public-channel error code '{code}'.", nameof(code));
}
