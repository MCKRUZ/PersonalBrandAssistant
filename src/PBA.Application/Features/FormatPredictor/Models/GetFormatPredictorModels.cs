using MediatR;
using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Application.Features.FormatPredictor.Queries;
using PBA.Domain.Common;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Models;

/// <summary>
/// The Models section (slice 7 plan 6), read-only: before the freeze, the gates; after it, the test's progress; once
/// scored, the verdict, its figures and, if Model A ships, the "should I start this?" table.
/// </summary>
public static class GetFormatPredictorModels
{
    public sealed record Query : IRequest<Result<FormatPredictorModelsDto>>;

    public sealed class Handler(IAppDbContext db, IFormatPredictorSettingsReader settingsReader)
        : IRequestHandler<Query, Result<FormatPredictorModelsDto>>
    {
        public async Task<Result<FormatPredictorModelsDto>> Handle(Query request, CancellationToken ct)
        {
            var s = settingsReader.Read();
            var source = (DataSource)s.Source;
            var synthetic = source == DataSource.Fixture;
            var headline = s.Tracking.Levels[1];
            if (!synthetic && !s.DerivedMetricsApproved)
            {
                return Result<FormatPredictorModelsDto>.Success(new FormatPredictorModelsDto(false, "NotApproved", ModelsWording.NotApproved,
                    "B1", headline, null, null, null, null, [], [], ModelsWording.LeftOut, s.Now));
            }
            var formats = await db.FormatDefinitions.AsNoTracking().OrderBy(f => f.Key).ToListAsync(ct);
            var freeze = await FreezeStore.LoadAsync(db, source, s.Tracking.ViewCountEpochs, ct);
            var dto = freeze is null
                ? await BeforeFreezeAsync(s, source, formats, ct)
                : await AfterFreezeAsync(s, freeze, formats, ct);
            return Result<FormatPredictorModelsDto>.Success(dto);
        }

        private async Task<FormatPredictorModelsDto> BeforeFreezeAsync(FormatPredictorSettingsView s, DataSource source,
            IReadOnlyList<FormatDefinition> formats, CancellationToken ct)
        {
            var f = FrozenSettings.From(s);
            var accepted = AcceptedVersions.For(source, await AcceptedVersions.PassedAsync(db, source, ct));
            var cohort = await ModelCohortLoader.LoadAsync(db, source, f, s.Labelling.LabellerVersion, s.Now, ct);
            var gate = FreezeSelection.Evaluate(cohort, f, accepted, s.Now);
            var m = f.Models;
            var training = gate.Training.GroupBy(t => t.A.FormatId).ToDictionary(g => g.Key, g => g.Count());
            var levels = f.Levels.Select(l =>
            {
                var successes = ModelTrainer.Successes([.. gate.Training.Where(t => t.Succeeded.ContainsKey(l))], l);
                return new LevelFitDto(l, false, successes, successes < m.MinTrainingSuccesses ? "Too few successes to fit." : null);
            }).ToList();
            var gateDto = new FreezeGateDto(gate.TrainingChannels, m.MinTrainingChannels, gate.Successes, m.MinTrainingSuccesses,
                gate.WithEarlyVideo, gate.WithUsableLabel, gate.LabelShare, m.LabelShareRequired, accepted is not null, gate.Block.ToString());
            return new FormatPredictorModelsDto(source == DataSource.Fixture, gate.Block == FreezeBlock.TooFewLabels ? "Blocked" : "Collecting",
                ModelsWording.Waiting(gate, m, f.HeadlineLevel), "B1", f.HeadlineLevel, gateDto, null, null, null,
                Counts(formats, cohort.ActiveFormatIds, training, new Dictionary<Guid, int>()), levels, ModelsWording.LeftOut, s.Now);
        }

        private async Task<FormatPredictorModelsDto> AfterFreezeAsync(FormatPredictorSettingsView s, LoadedFreeze freeze,
            IReadOnlyList<FormatDefinition> formats, CancellationToken ct)
        {
            var f = freeze.Settings;
            var row = freeze.Row;
            var cohort = await ModelCohortLoader.LoadAsync(db, row.Source, f, s.Labelling.LabellerVersion, s.Now, ct);
            var window = TestSet.Window(row, f, cohort.Channels);
            var members = TestSet.Members(row, f, cohort.Channels, window);
            var finished = members.Count(c => FreezeSelection.Counted(c.Results[f.HeadlineLevel]));
            var b1 = freeze.At(f.HeadlineLevel).FirstOrDefault(v => v.Row.Kind == FormatModelKind.B1)?.Model;
            var training = b1?.FormatChannels is { } counts
                ? b1.FormatIds.Zip(counts).ToDictionary(x => x.First, x => x.Second)
                : [];
            var test = members.GroupBy(c => c.FormatId).ToDictionary(g => g.Key, g => g.Count());
            var freezeDto = new FreezeDto(row.FrozenAt, row.TrainingChannels, row.AcceptedLabellerVersions, row.SlotsPerFormat,
                row.TestCloseBy, window.CloseAt, window.Reason.ToString(), window.ClosedBy(s.Now), window.ScoreAt, members.Count, finished,
                row.RangeTail);
            var levels = f.Levels.Select(l => freeze.At(l).FirstOrDefault() is { } v
                ? new LevelFitDto(l, true, v.Row.TrainingSuccesses, null)
                : new LevelFitDto(l, false, null, "Too few successes to fit.")).ToList();
            var verdictRow = await db.FormatModelVerdicts.AsNoTracking().SingleOrDefaultAsync(v => v.FreezeId == row.Id, ct);
            var verdict = verdictRow is null ? null : Verdict(verdictRow, f);
            var aShips = verdictRow?.ModelA == ModelVerdictKind.Ships;
            var headlineText = verdict?.SentenceA
                ?? ModelsWording.Frozen(row.FrozenAt, finished, members.Count, window.ScoreAt, window.ClosedBy(s.Now));
            return new FormatPredictorModelsDto(row.Source == DataSource.Fixture, verdict is null ? "Frozen" : "Scored", headlineText,
                aShips ? "Model A" : "B1", f.HeadlineLevel, null, freezeDto, verdict, aShips ? Owner(freeze, formats) : null,
                Counts(formats, row.FormatIds, training, test), levels, ModelsWording.LeftOut, s.Now);
        }

        private static ModelVerdictDto Verdict(FormatModelVerdict v, FrozenSettings f)
        {
            var figures = ModelJson.Read<VerdictFigures>(v.FiguresJson);
            var min = f.Models.MinScoredChannels;
            var gains = figures.Levels.FirstOrDefault(l => l.Level == figures.HeadlineLevel)?.Gains ?? [];
            bool Beat(FormatModelKind candidate, FormatModelKind comparison) =>
                ModelScoring.Gain(gains, candidate, comparison) is { } g && g.Gain.Low > 0;
            return new ModelVerdictDto(v.ModelA.ToString(), v.ModelB.ToString(),
                ModelsWording.ModelA(v.ModelA, figures.ModelAFailed, v.ScoredChannels, min,
                    Beat(FormatModelKind.A, FormatModelKind.B1), Beat(FormatModelKind.A0, FormatModelKind.B1)),
                ModelsWording.ModelB(v.ModelB, figures.ModelBFailed, v.ScoredChannels, min), v.ScoredAt, figures);
        }

        private static OwnerTableDto? Owner(LoadedFreeze freeze, IReadOnlyList<FormatDefinition> formats)
        {
            var a = freeze.At(freeze.Settings.HeadlineLevel).FirstOrDefault(v => v.Row.Kind == FormatModelKind.A)?.Model;
            if (a?.Owner is not { } table)
            {
                return null;
            }
            var byId = formats.ToDictionary(x => x.Id);
            var trained = a.FormatChannels is { } counts ? a.FormatIds.Zip(counts).ToDictionary(x => x.First, x => x.Second) : [];
            var rows = table.Cells.Where(c => byId.ContainsKey(c.FormatId)).Select(c =>
            {
                var d = byId[c.FormatId];
                return new OwnerRowDto(c.FormatId, d.Key, d.Name, c.Long, c.Shorts, trained.GetValueOrDefault(c.FormatId), d.AiFeasibility,
                    d.WorkPerVideo);
            }).ToList();
            var extrapolation = table.NearCount < OwnerTable.FewNear;
            return new OwnerTableDto(table.NearCount, extrapolation, table.Refits, ModelsWording.Owner(extrapolation, table.NearCount), rows);
        }

        private static IReadOnlyList<ModelFormatCountDto> Counts(IReadOnlyList<FormatDefinition> formats, IReadOnlyList<Guid> shown,
            IReadOnlyDictionary<Guid, int> training, IReadOnlyDictionary<Guid, int> test)
        {
            var ids = shown.Concat(training.Keys).ToHashSet();
            return [.. formats.Where(x => ids.Contains(x.Id)).Select(x =>
                new ModelFormatCountDto(x.Id, x.Key, x.Name, training.GetValueOrDefault(x.Id), test.GetValueOrDefault(x.Id)))];
        }
    }
}
