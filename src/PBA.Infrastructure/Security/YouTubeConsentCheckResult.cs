namespace PBA.Infrastructure.Security;

// What one run of the YouTube consent check found. DeletionDueAt is set only while every stored YouTube
// token is failing and the data has not been deleted yet.
public sealed record YouTubeConsentCheckResult(
    int Checked,
    int Failing,
    DateTimeOffset? DeletionDueAt,
    bool Purged);
