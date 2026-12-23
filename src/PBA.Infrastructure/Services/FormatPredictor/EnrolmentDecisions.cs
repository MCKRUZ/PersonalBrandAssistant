using PBA.Application.Features.FormatPredictor.Enrolment;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>Writes an enrolment decision and the channel state it implies. Nothing here is saved; the caller saves.</summary>
internal static class EnrolmentDecisions
{
    public static EnrolmentOutcome Apply(ApplicationDbContext db, EnrolmentRunState run, CohortChannel channel, EnrolmentVerdict verdict)
    {
        var outcome = verdict.Outcome ?? throw new InvalidOperationException("A provisional verdict can't be persisted.");
        db.EnrolmentDecisions.Add(Create(run, channel.Id, outcome, verdict.Reasons));
        channel.ReusedAccount = verdict.ReusedAccount;
        channel.Status = outcome switch
        {
            EnrolmentOutcome.Enrolled => CohortStatus.Enrolled,
            EnrolmentOutcome.Deferred => CohortStatus.Deferred,
            _ => CohortStatus.Rejected,
        };
        channel.NextEvaluationAt = outcome == EnrolmentOutcome.Deferred
            ? run.Now.AddDays(run.Settings.DeferredRecheckDays)
            : null;
        if (outcome == EnrolmentOutcome.Enrolled)
        {
            channel.EnrolledAt = run.Now;
            channel.AgeAtEnrolmentDays = verdict.AgeDays;
        }

        return outcome;
    }

    public static EnrolmentDecision Create(EnrolmentRunState run, Guid channelId, EnrolmentOutcome outcome,
        IReadOnlyList<EnrolmentReasonResult> reasons) => new()
    {
        CohortChannelId = channelId, DecidedAt = run.Now, Outcome = outcome, Reasons = reasons,
        RulesVersion = run.Settings.RulesVersion, Source = run.Source,
    };
}
