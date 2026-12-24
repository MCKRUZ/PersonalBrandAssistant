using FluentValidation;
using MediatR;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Application.Features.FormatPredictor.Queries;
using PBA.Application.Features.FormatPredictor.Tracking;
using PBA.Domain.Common;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Results;

/// <summary>
/// The results page (slice 5 plan section 5), computed on request from the active source. Reads only; stores
/// nothing. Level defaults to the headline level (the middle configured level); a level must be configured or
/// stored. Epoch defaults to the epoch with the most resolved channels; a given epoch must be a known boundary.
/// </summary>
public static class GetFormatPredictorResults
{
    public sealed record Query(long? Level = null, DateOnly? Epoch = null) : IRequest<Result<FormatPredictorResultsDto>>;

    public sealed class Validator : AbstractValidator<Query>
    {
        public Validator() => RuleFor(q => q.Level).GreaterThan(0).When(q => q.Level is not null);
    }

    public sealed class Handler(IAppDbContext db, IFormatPredictorSettingsReader settingsReader)
        : IRequestHandler<Query, Result<FormatPredictorResultsDto>>
    {
        public async Task<Result<FormatPredictorResultsDto>> Handle(Query request, CancellationToken ct)
        {
            var s = settingsReader.Read();
            var source = (DataSource)s.Source;
            var cohort = await ResultsLoader.LoadAsync(db, source, s.Tracking.ReadingDay, s.Labelling.LabellerVersion, ct);
            var headlineLevel = s.Tracking.Levels[1];
            var level = request.Level ?? headlineLevel;
            var levels = s.Tracking.Levels.Concat(cohort.StoredLevels).Distinct().Order().ToList();
            if (!levels.Contains(level))
            {
                return Result<FormatPredictorResultsDto>.ValidationFailure([$"Level must be one of {string.Join(", ", levels)}."]);
            }

            if (request.Epoch is { } asked && !s.Tracking.ViewCountEpochs.Contains(asked))
            {
                return Result<FormatPredictorResultsDto>.ValidationFailure(
                    [$"Epoch must be one of {string.Join(", ", s.Tracking.ViewCountEpochs.Select(e => e.ToString("yyyy-MM-dd")))}."]);
            }

            return Result<FormatPredictorResultsDto>.Success(Assemble(s, source, cohort, level, headlineLevel, levels, request.Epoch));
        }

        private static FormatPredictorResultsDto Assemble(FormatPredictorSettingsView s, DataSource source, LoadedCohort cohort,
            long level, long headlineLevel, IReadOnlyList<long> levels, DateOnly? askedEpoch)
        {
            var judged = CohortJudge.Judge(cohort.Channels, CohortJudge.SettingsFor(s, level, onTimeOnly: false), s.Now);
            var epochs = EpochOptions(judged, s);
            var defaultEpoch = epochs.Single(e => e.IsDefault).StartedOn;
            var epoch = askedEpoch ?? defaultEpoch;
            var inEpoch = judged.Where(c => c.Epoch == epoch).ToList();
            var enrolled = inEpoch.Where(c => c.Result is not null).ToList();
            var isHeadlineView = level == headlineLevel;
            var table = FormatTableBuilder.Build(enrolled, cohort.Formats, s.Results, level, headlineLevel, isHeadlineView,
                epoch == defaultEpoch);

            var enrolledChannels = enrolled.Select(c => c.Channel).ToList();
            var splits = SplitBuilder.Build(new SplitInputs(enrolled,
                    levels.ToDictionary(l => l, l => CohortJudge.Judge(enrolledChannels, CohortJudge.SettingsFor(s, l, false), s.Now)),
                    CohortJudge.Judge(enrolledChannels, CohortJudge.SettingsFor(s, level, onTimeOnly: true), s.Now)),
                cohort.Formats, s.Results.PaceBands, level);
            var synthetic = source == DataSource.Fixture;
            var resultDueDays = CohortJudge.SettingsFor(s, level, false).ResultDueDays;

            return new FormatPredictorResultsDto(ResultsWording.Ours, synthetic, level, isHeadlineView, epoch, epochs, levels,
                FunnelBuilder.Build(inEpoch, cohort.Formats), table.B0, table.Rows, table.Spread, table.Verdict, table.ChangeOurMinds,
                splits, LabelledViewBuilder.Build(enrolled, cohort.Formats, cohort.Labels, synthetic, s.Results.Draws),
                ResultsWording.RetentionNote(s.DerivedMetricsApproved, s.Results.UnapprovedKeptDays, s.Results.ApprovedKeptMonths,
                    resultDueDays),
                [ResultsWording.DiscoveryLimit, ResultsWording.PoolingLimit, ResultsWording.ShrinkageNote], s.Now);
        }

        /// <summary>Every configured boundary, plus "before the first" when a channel falls there. The default has
        /// the most channels in its headline rate; a tie goes to the later epoch. With no resolved channel at all,
        /// the default is the epoch in force now.</summary>
        private static IReadOnlyList<EpochOptionDto> EpochOptions(IReadOnlyList<JudgedChannel> judged, FormatPredictorSettingsView s)
        {
            var known = s.Tracking.ViewCountEpochs.Select(e => (DateOnly?)e).ToList();
            if (judged.Any(c => c.Epoch is null))
            {
                known.Insert(0, null);
            }

            var resolved = known.Select(e => (Epoch: e, Count: judged.Count(c => c.Epoch == e
                && c.Result?.Outcome is ChannelOutcome.Success or ChannelOutcome.Failure))).ToList();
            var best = resolved.Max(r => r.Count);
            var chosen = best > 0
                ? resolved.Last(r => r.Count == best).Epoch
                : ViewCountEpoch.Classify(s.Now, 0, s.Tracking.ViewCountEpochs).EpochStartedOn;
            if (!known.Contains(chosen))
            {
                known.Insert(0, chosen);
                resolved.Insert(0, (chosen, 0));
            }

            return [.. resolved.Select(r => new EpochOptionDto(r.Epoch, r.Count, r.Epoch == chosen))];
        }
    }
}
