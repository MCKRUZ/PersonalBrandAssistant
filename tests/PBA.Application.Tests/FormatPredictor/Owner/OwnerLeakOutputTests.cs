using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Moq;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Enrolment;
using PBA.Application.Features.FormatPredictor.Models;
using PBA.Application.Features.FormatPredictor.Queries;
using PBA.Application.Features.FormatPredictor.Results;
using PBA.Application.Tests.FormatPredictor.Results;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;
using Xunit;
using static PBA.Application.Tests.FormatPredictor.GetFormatPredictorStatusHandlerTests;

namespace PBA.Application.Tests.FormatPredictor.Owner;

// Slice 8 plan, section 3, "Every output": the owner's channels must change nothing the study reports or decides.
// The study world is seeded once and copied row for row into twins, so every ID matches; one twin also gets owner
// channels in every format, at every enrolment time, some succeeding and some failing. Both twins then run the same
// modelling stages at the same instants, and every page and every stored study row must come out identical. Rows
// decided during the run (freeze, training set, predictions, verdict) are compared as stored, because a page read
// afterwards can't show what influenced them. A twin with no owner rows proves the comparison itself is stable.
public class OwnerLeakOutputTests
{
    private const int Slots = 30;
    private static readonly DateTimeOffset TrainingEnrolled = Now.AddDays(-200);
    internal static readonly DateTimeOffset FreezeRun = Now.AddDays(-100);
    private static readonly DateTimeOffset TestEnrolled = FreezeRun.AddDays(1);
    private static readonly DateTimeOffset[] ModellingRuns =
        [FreezeRun, TestEnrolled.AddDays(29), TestEnrolled.AddDays(38), TestEnrolled.AddDays(78 + 7 + 1)];

    private static readonly Regex GuidPattern = new(
        "[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}", RegexOptions.Compiled);

    private static readonly JsonSerializerOptions Json = new()
    {
        ReferenceHandler = ReferenceHandler.IgnoreCycles, Converters = { new JsonStringEnumConverter() },
    };

    internal static FormatPredictorSettingsView World() => Settings() with
    {
        StratumTarget = Slots,
        Models = new ModelsSettingsView(21, 30, 21, 3, 7, 30, 5, 0.8, 10, 0.005, 280, 7, 20, 7),
    };

    // The modelling runner's world (ModellingRunnerTests): two formats, 20 training and 10 test channels each,
    // plus channels that never enrolled, so the funnel has every bucket.
    internal static ApplicationDbContext StudyWorld()
    {
        var db = CreateContext();
        Guid[] formats = [ResultsSeed.AddFormat(db, "story").Id, ResultsSeed.AddFormat(db, "list", FormatLength.LikelyShort).Id];
        foreach (var (format, i) in formats.Select((f, i) => (f, i)))
        {
            for (var c = 0; c < 20; c++)
            {
                ResultsSeed.Enrolled(db, format, [.. Enumerable.Repeat(new SeedVideo(c < 6 + i), 5)], TrainingEnrolled);
            }

            for (var c = 0; c < Slots - 20; c++)
            {
                ResultsSeed.Enrolled(db, format, [.. Enumerable.Repeat(new SeedVideo(c < 3), 5)], TestEnrolled);
            }

            ResultsSeed.Rejected(db, format, EnrolmentRule.Subscribers);
            ResultsSeed.NotEnrolled(db, format, CohortStatus.Candidate);
        }

        db.SaveChanges();
        db.ChangeTracker.Clear();
        return db;
    }

    // Owner channels in every format at each enrolment time: a success, a failure and a quitter (one video).
    private static void AddOwnerChannels(ApplicationDbContext db)
    {
        foreach (var format in db.FormatDefinitions.Select(f => f.Id).ToList())
        {
            foreach (var at in new[] { TrainingEnrolled, TestEnrolled, ResultsSeed.DueEnrolment })
            {
                ResultsSeed.Enrolled(db, format, [.. Enumerable.Repeat(new SeedVideo(true), 5)], at, uploadsSeen: 0, source: DataSource.OwnerFixture);
                ResultsSeed.Enrolled(db, format, [.. Enumerable.Repeat(new SeedVideo(false), 5)], at, uploadsSeen: 0, source: DataSource.OwnerFixture);
                ResultsSeed.Enrolled(db, format, [new SeedVideo(true)], at, uploadsSeen: 0, source: DataSource.OwnerFixture);
            }
        }

        db.SaveChanges();
    }

    [Fact]
    public async Task OwnerChannels_ChangeNoStudyOutput_NorAnyStoredStudyRow()
    {
        using var seed = StudyWorld();
        var pinned = SeededIds(seed);
        using var control = Clone(seed);
        using var withOwner = Clone(seed);
        AddOwnerChannels(withOwner);
        Assert.NotEmpty(withOwner.CohortChannels.Where(c => c.Source == DataSource.OwnerFixture));

        var baseline = await RunAsync(seed, pinned);
        Assert.Equal(baseline, await RunAsync(control, pinned));

        // The comparison means something only if the study world really froze, predicted and reached a verdict.
        Assert.Single(seed.FormatModelFreezes);
        Assert.NotEmpty(seed.FormatModelVersions);
        Assert.Single(seed.FormatModelVerdicts);

        var owned = await RunAsync(withOwner, pinned);
        Assert.Equal(baseline.Pages, owned.Pages);
        Assert.Equal(baseline.Rows, owned.Rows);
    }

    private sealed record Outputs(IReadOnlyList<string> Pages, IReadOnlyList<string> Rows)
    {
        public bool Equals(Outputs? other) => other is not null && Pages.SequenceEqual(other.Pages) && Rows.SequenceEqual(other.Rows);

        public override int GetHashCode() => Pages.Count;
    }

    private static async Task<Outputs> RunAsync(ApplicationDbContext db, IReadOnlySet<Guid> pinned)
    {
        var s = World();
        foreach (var at in ModellingRuns)
        {
            Assert.NotEqual(ModellingEndings.NotApproved, (await ModellingRunner.RunAsync(db, s, at, CancellationToken.None)).Ending);
        }

        var reader = new Mock<IFormatPredictorSettingsReader>();
        reader.Setup(r => r.Read()).Returns(s);
        var health = new Mock<IRetentionHealth>();
        var verdict = Healthy(new RetentionRun { Id = Guid.Empty, StartedAt = Now.AddHours(-1), CompletedAt = Now.AddHours(-1) });
        health.Setup(h => h.CheckAsync(It.IsAny<CancellationToken>())).ReturnsAsync(verdict);

        var pages = new List<string>();
        foreach (long? level in new long?[] { null, 1_000, 10_000, 100_000 })
        {
            var page = await new GetFormatPredictorResults.Handler(db, reader.Object)
                .Handle(new GetFormatPredictorResults.Query(level), CancellationToken.None);
            Assert.True(page.IsSuccess, string.Join("; ", page.Errors));
            pages.Add(Normalise(JsonSerializer.Serialize(page.Value, Json), pinned));
        }

        var models = await new GetFormatPredictorModels.Handler(db, reader.Object).Handle(new GetFormatPredictorModels.Query(), CancellationToken.None);
        Assert.True(models.IsSuccess, string.Join("; ", models.Errors));
        pages.Add(Normalise(JsonSerializer.Serialize(models.Value, Json), pinned));

        var status = await new GetFormatPredictorStatus.Handler(db, reader.Object, health.Object)
            .Handle(new GetFormatPredictorStatus.Query(), CancellationToken.None);
        Assert.True(status.IsSuccess, string.Join("; ", status.Errors));
        // Quota, collector and live-week figures describe the calls made, and the owner's calls share Google's quota.
        pages.Add(Normalise(JsonSerializer.Serialize(new { status.Value!.Strata, status.Value.Tracking, status.Value.OurLabels }, Json), pinned));

        return new Outputs(pages, StudyRows(db, pinned));
    }

    // Every stored row that isn't the owner's, in every table, with IDs made by the run replaced, then sorted.
    private static List<string> StudyRows(ApplicationDbContext db, IReadOnlySet<Guid> pinned)
    {
        var rows = new List<string>();
        foreach (var type in RootTypes(db))
        {
            var source = type.ClrType.GetProperty(nameof(CohortChannel.Source));
            foreach (var row in Load(db, type.ClrType))
            {
                if (source?.GetValue(row) is DataSource s && s.IsOwner())
                {
                    continue;
                }

                rows.Add($"{type.ClrType.Name} {Normalise(JsonSerializer.Serialize(row, type.ClrType, Json), pinned)}");
            }
        }

        rows.Sort(StringComparer.Ordinal);
        return rows;
    }

    private static string Normalise(string json, IReadOnlySet<Guid> pinned) =>
        GuidPattern.Replace(json, m => pinned.Contains(Guid.Parse(m.Value)) ? m.Value : "run-made-id");

    private static HashSet<Guid> SeededIds(ApplicationDbContext db) =>
    [
        .. RootTypes(db).SelectMany(t => Load(db, t.ClrType).SelectMany(row => t.FindPrimaryKey()!.Properties
            .Select(p => p.PropertyInfo?.GetValue(row)).OfType<Guid>())),
    ];

    private static ApplicationDbContext Clone(ApplicationDbContext from)
    {
        var to = CreateContext();
        foreach (var type in RootTypes(from))
        {
            to.AddRange(Load(from, type.ClrType));
        }

        to.SaveChanges();
        to.ChangeTracker.Clear();
        return to;
    }

    private static IEnumerable<Microsoft.EntityFrameworkCore.Metadata.IEntityType> RootTypes(DbContext db) => db.Model.GetEntityTypes()
        .Where(t => !t.IsOwned() && t.BaseType is null && t.FindPrimaryKey() is not null && !t.HasSharedClrType)
        .OrderBy(t => t.ClrType.Name, StringComparer.Ordinal);

    private static List<object> Load(DbContext db, Type clr)
    {
        var set = typeof(DbContext).GetMethod(nameof(DbContext.Set), Type.EmptyTypes)!.MakeGenericMethod(clr).Invoke(db, null)!;
        return [.. ((IQueryable<object>)set).AsNoTracking()];
    }
}
