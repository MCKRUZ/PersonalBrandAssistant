using PBA.Application.Features.FormatPredictor.Models;
using PBA.Application.Features.FormatPredictor.Queries;
using PBA.Application.Features.FormatPredictor.Results;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Application.Tests.FormatPredictor.Models;

/// <summary>Builders for slice 7's pure core. Small minimums, so a test needs only a handful of channels.</summary>
internal static class ModelTestData
{
    public static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    public static readonly Guid F1 = new("00000000-0000-0000-0000-0000000000f1");
    public static readonly Guid F2 = new("00000000-0000-0000-0000-0000000000f2");
    public static readonly long[] Levels = [1000, 10000, 100000];

    public static ModelsSettingsView ModelSettings(int minChannels = 4, int minSuccesses = 1, int minScored = 1) =>
        new(21, 30, 21, 3, 7, minChannels, minSuccesses, 0.8, minScored, 0.005, 280, 7, 1, 7);

    public static SnapshotRules Rules { get; } = new(21, 30, 21, 3, 7, 7, 14, 2);

    // ObservationDays 56 + grace 6 + reading day 14 + tolerance 2 = 78 days to a result.
    public static FrozenSettings Settings(ModelsSettingsView? m = null, IReadOnlyList<DateOnly>? epochs = null) => new(
        new OutcomeSettings(10000, 56, 6, 14, 2, epochs ?? [], 0.5, 0.5), Levels, m ?? ModelSettings(), Rules, FeatureSet.Version);

    public static ChannelResult Result(ChannelOutcome outcome, DateOnly? epoch = null) =>
        new(outcome, false, 3, 0, 0, epoch, ChannelLength.Long, false, false);

    public static SnapshotFeatures Record(Guid format, int uploads = 3, params SnapshotVideo[] videos) =>
        new(format, uploads, 1.5, 20, videos);

    public static SnapshotVideo Video(bool? shorts = false, string? version = "v1", StoryType story = StoryType.Explainer) =>
        new(Guid.NewGuid(), shorts, version is null ? [] : [new SnapshotLabel(story, version)], null, null, false);

    /// <summary>An enrolled channel with the same outcome at every level and both feature records.</summary>
    public static ModelChannel Channel(DateTimeOffset enrolledAt, ChannelOutcome outcome, Guid? format = null,
        SnapshotFeatures? features = null, DateOnly? epoch = null, bool snapshots = true)
    {
        var f = format ?? F1;
        var feats = features ?? Record(f, 3, Video());
        var id = Guid.NewGuid();
        return new ModelChannel(id, f, enrolledAt, Levels.ToDictionary(l => l, _ => Result(outcome, epoch)),
            snapshots ? new StoredSnapshot(Guid.NewGuid(), feats) : null, snapshots ? new StoredSnapshot(Guid.NewGuid(), feats) : null);
    }

    public static FormatModelFreeze FreezeRow(DateTimeOffset frozenAt, IReadOnlyList<Guid> formats, int slots, DateOnly? epoch = null) => new()
    {
        Id = Guid.NewGuid(), FrozenAt = frozenAt, OutcomeSettingsJson = "{}", OutcomeSettingsHash = "x", RangeTail = 0.005,
        AcceptedLabellerVersions = [], FormatIds = formats, SlotsPerFormat = slots, TestCloseBy = frozenAt.AddDays(280),
        GraceDays = 7, TrainingChannels = 0, Epoch = epoch, Source = DataSource.Fixture,
    };

    /// <summary>A freeze with one B1 version per kind, each predicting a fixed rate (enough for scoring tests).</summary>
    public static LoadedFreeze Freeze(FormatModelFreeze row, IReadOnlySet<string>? accepted = null)
    {
        var versions = new[] { FormatModelKind.B1, FormatModelKind.A0, FormatModelKind.A, FormatModelKind.B }
            .Select(kind => new LoadedVersion(
                new FormatModelVersion
                {
                    Id = Guid.NewGuid(), FreezeId = row.Id, Kind = kind, Level = 10000, TrainingChannels = 1, TrainingSuccesses = 1,
                    FeatureSetVersion = FeatureSet.Version, Seed = 7, ModelJson = "{}", CreatedAt = row.FrozenAt, Source = row.Source,
                },
                new FittedModel(FormatModelKind.B1, 10000, [], [], 0.2, null, null)))
            .ToList();
        return new LoadedFreeze(row, Settings(), accepted, versions);
    }
}
