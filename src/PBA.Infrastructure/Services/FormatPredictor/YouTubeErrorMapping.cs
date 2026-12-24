using System.Text.Json;
using Google;
using PBA.Application.Common.Interfaces;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Turns a Google error answer into one of the predictor's codes (plan slice 6, section 3). Reasons are
/// matched first, then the HTTP status. The detail text is built only from the method, the status and the
/// matched reason, never from Google's message or body: a key error can echo the key, and a parse failure
/// can echo the response.
/// </summary>
internal static class YouTubeErrorMapping
{
    // Legacy reasons in error.errors[].reason that mean the key itself is bad, blocked or not enabled.
    private static readonly HashSet<string> KeyReasons = new(StringComparer.Ordinal)
    {
        "keyInvalid", "keyExpired", "accessNotConfigured", "ipRefererBlocked",
    };

    // google.api.ErrorReason values in error.details[].reason (ErrorInfo) that mean the same. Any
    // API_KEY_* reason (invalid, service blocked, referrer, IP or app blocked) counts too.
    private static readonly HashSet<string> KeyDetailReasons = new(StringComparer.Ordinal)
    {
        "SERVICE_DISABLED", "CONSUMER_SUSPENDED", "CONSUMER_INVALID", "BILLING_DISABLED",
    };

    private static readonly HashSet<string> NotFoundReasons = new(StringComparer.Ordinal)
    {
        "playlistNotFound", "channelNotFound", "videoNotFound",
    };

    private static readonly HashSet<string> RateReasons = new(StringComparer.Ordinal)
    {
        "rateLimitExceeded", "userRateLimitExceeded",
    };

    public static (string Code, string Detail) FromGoogle(GoogleApiException ex, string method)
    {
        var reasons = (ex.Error?.Errors ?? [])
            .Select(e => e?.Reason)
            .Where(r => !string.IsNullOrEmpty(r))
            .Select(r => r!)
            .ToList();
        var detailReasons = DetailReasons(ex.Error?.ErrorResponseContent);
        var status = (int)ex.HttpStatusCode;
        var code = Classify(status, reasons, detailReasons);
        var shown = reasons.Concat(detailReasons).FirstOrDefault(IsKnownReason) ?? "other";
        return (code, $"{method} failed: HTTP {status}, reason {shown}");
    }

    internal static string Classify(int status, IReadOnlyCollection<string> reasons, IReadOnlyCollection<string> detailReasons)
    {
        if (status == 401 || reasons.Any(KeyReasons.Contains)
            || detailReasons.Any(r => r.StartsWith("API_KEY_", StringComparison.Ordinal) || KeyDetailReasons.Contains(r)))
        {
            return PublicChannelErrorCodes.Misconfigured;
        }

        if (reasons.Contains("quotaExceeded"))
        {
            return PublicChannelErrorCodes.QuotaExceeded;
        }

        // A 429 is a rate limit whatever its reason says; splitting it would only send more calls.
        if (status == 429 || reasons.Any(RateReasons.Contains))
        {
            return PublicChannelErrorCodes.RateLimited;
        }

        if (status == 404 && reasons.Any(NotFoundReasons.Contains))
        {
            return PublicChannelErrorCodes.NotFound;
        }

        // 5xx is an outage; a status below 400 is an answer the SDK could not read. Neither is about an ID.
        return status >= 500 || status < 400
            ? PublicChannelErrorCodes.Transient
            : PublicChannelErrorCodes.Upstream;
    }

    // error.details[].reason from the raw body. A body that isn't the expected JSON (a 5xx HTML page) has none.
    internal static IReadOnlyList<string> DetailReasons(string? body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return [];
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("error", out var error)
                || error.ValueKind != JsonValueKind.Object
                || !error.TryGetProperty("details", out var details)
                || details.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            return details.EnumerateArray()
                .Where(d => d.ValueKind == JsonValueKind.Object
                    && d.TryGetProperty("reason", out var r) && r.ValueKind == JsonValueKind.String)
                .Select(d => d.GetProperty("reason").GetString()!)
                .ToList();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    // Reasons shown in the detail text for no other purpose than reading a log.
    private static readonly HashSet<string> OtherShownReasons = new(StringComparer.Ordinal)
    {
        "quotaExceeded", "backendError", "forbidden", "invalidParameter", "badRequest", "notFound",
    };

    // Only a reason name this code already knows is shown, so no text Google wrote (a key it echoed included)
    // reaches a log. API_KEY_* names are upper case and underscores only, which no API key is.
    private static bool IsKnownReason(string r) =>
        KeyReasons.Contains(r) || KeyDetailReasons.Contains(r) || NotFoundReasons.Contains(r) || RateReasons.Contains(r)
        || OtherShownReasons.Contains(r)
        || (r.StartsWith("API_KEY_", StringComparison.Ordinal) && r.Length <= 48 && r.All(c => char.IsAsciiLetterUpper(c) || c == '_'));
}
