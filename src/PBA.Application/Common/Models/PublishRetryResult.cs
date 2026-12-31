namespace PBA.Application.Common.Models;

public enum RetryOutcome
{
    /// <summary>The retry sent the post and the platform accepted it.</summary>
    Published,

    /// <summary>The retry ran and failed, or could not run at all. The message says why.</summary>
    Failed,

    /// <summary>Skipped: another attempt to post the same thing is still running.</summary>
    AlreadyPosting,

    /// <summary>Skipped: the post is already out on this platform.</summary>
    AlreadyPublished,

    /// <summary>Skipped: the post was rescheduled and PBA will send it at its new slot.</summary>
    StillScheduled
}

/// <summary>
/// What a retry did. A skipped retry sends nothing, and the person who asked for it has to be told so
/// rather than being left to assume it posted.
/// </summary>
/// <param name="WaitingUntil">When PBA will send a post that is still scheduled.</param>
public record PublishRetryResult(
    RetryOutcome Outcome,
    string? Message = null,
    string? PublishedUrl = null,
    DateTimeOffset? WaitingUntil = null);
