using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Dtos;

namespace PBA.Application.Features.FormatPredictor.Queries;

/// <summary>
/// Points 2 to 6 of Q26 (plan slice 6, section 2): what one quota day must show to pass. Each failing point is
/// named in plain words, so the report says why a day failed. Point 1 is Google's own count, which only the Cloud
/// Console shows. "Done" for tracking and the sweep counts every reading or check Google answered, returned or
/// omitted, so a vanished video doesn't make a day fail.
/// </summary>
public static class LiveDayVerdict
{
    // Enrolment can wait, so most endings are fine for it; these three mean the source itself was refused or broken.
    private static readonly HashSet<string> EnrolmentFailingEndings = new(StringComparer.Ordinal)
    {
        PublicChannelErrorCodes.Misconfigured, PublicChannelErrorCodes.QuotaExceeded, PublicChannelErrorCodes.NotApproved,
    };

    private static readonly HashSet<string> NoFailingEndings = [];

    public static IReadOnlyList<string> FailingPoints(
        bool quotaExceeded, int attempts, int retentionRefusals, IReadOnlyList<LiveStepDto> steps, int searches)
    {
        var failing = new List<string>();
        if (quotaExceeded)
        {
            failing.Add("2: Google answered quotaExceeded");
        }

        if (attempts == 0)
        {
            failing.Add(retentionRefusals > 0
                ? $"3: no attempt ran; retention refused {retentionRefusals} times"
                : "3: no attempt ran");
        }

        var byName = steps.ToDictionary(s => s.Step, StringComparer.Ordinal);
        foreach (var name in new[] { CollectorStepNames.Tracking, CollectorStepNames.ExistenceSweep })
        {
            DeadlineStep(name, byName.GetValueOrDefault(name), failing);
        }

        Discovery(byName.GetValueOrDefault(CollectorStepNames.Discovery), searches, failing);
        WaitingStep(CollectorStepNames.Enrolment, byName.GetValueOrDefault(CollectorStepNames.Enrolment),
            EnrolmentFailingEndings, failing);
        WaitingStep(CollectorStepNames.Labelling, byName.GetValueOrDefault(CollectorStepNames.Labelling), NoFailingEndings, failing);
        return failing;
    }

    // Point 4: tracking and the sweep have deadlines, so they must finish everything due.
    private static void DeadlineStep(string name, LiveStepDto? step, List<string> failing)
    {
        if (step is null)
        {
            failing.Add($"4: {name} never ran");
        }
        else if (step.LastEnding != CollectorStepEndings.Finished)
        {
            failing.Add($"4: {name} ended {step.LastEnding}");
        }
        else if (step.Done < step.Due)
        {
            failing.Add($"4: {name} answered {step.Done} of {step.Due} due");
        }
    }

    // Point 5: at least one answered search, unless every format is full (discovery's due count is the formats
    // below target, so zero means full). Its ending doesn't fail the day.
    private static void Discovery(LiveStepDto? step, int searches, List<string> failing)
    {
        if (step is null)
        {
            failing.Add($"5: {CollectorStepNames.Discovery} never ran");
        }
        else if (searches == 0 && step.Due > 0)
        {
            failing.Add($"5: no search answered, with {step.Due} formats below target");
        }
    }

    // Point 6: the steps that can wait must have run and ended any way the code table doesn't mark as failing.
    // Labelling makes no YouTube calls, so none of its endings fail a quota day; the report lists them anyway.
    private static void WaitingStep(string name, LiveStepDto? step, IReadOnlySet<string> failingEndings, List<string> failing)
    {
        if (step is null)
        {
            failing.Add($"6: {name} never ran");
        }
        else if (failingEndings.Contains(step.LastEnding))
        {
            failing.Add($"6: {name} ended {step.LastEnding}");
        }
    }
}
