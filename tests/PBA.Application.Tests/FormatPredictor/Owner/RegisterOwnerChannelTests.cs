using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PBA.Application.Features.FormatPredictor.Models;
using PBA.Application.Features.FormatPredictor.Owner;
using PBA.Application.Features.FormatPredictor.Results;
using PBA.Application.Features.FormatPredictor.Results.Statistics;
using PBA.Domain.Common;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;
using PBA.Application.Tests.FormatPredictor.Results;
using Xunit;
using static PBA.Application.Tests.FormatPredictor.GetFormatPredictorStatusHandlerTests;

namespace PBA.Application.Tests.FormatPredictor.Owner;

// Slice 8 plan, 4.1 and Q42-Q45: a prediction counts only if it was saved before the channel posted, so registration
// refuses a channel with any public video and writes nothing; what it locks is exactly what the results page showed for
// the epoch the channel will be measured in, and can be recomputed from what it stored.
public class RegisterOwnerChannelTests
{
    private static readonly DateOnly Epoch = new(2025, 3, 31);

    private static (OwnerTestWorld World, FormatDefinition Format, FormatDefinition Other) Seeded()
    {
        var w = new OwnerTestWorld();
        var format = ResultsSeed.AddFormat(w.Db, "story");
        var other = ResultsSeed.AddFormat(w.Db, "list");
        ResultsSeed.Channels(w.Db, format.Id, 3, 8);
        ResultsSeed.Channels(w.Db, other.Id, 5, 6);
        w.Db.SaveChanges();
        return (w, format, other);
    }

    [Fact]
    public async Task Register_NewChannel_LocksB1AndB0AtEveryLevel_AndEnrolsIt()
    {
        var (w, format, _) = Seeded();
        using var _w = w;

        var result = await w.RegisterAsync(OwnerTestWorld.NewChannel, format.Id, OwnerPlannedLength.Shorts);

        Assert.True(result.IsSuccess, string.Join("; ", result.Errors));
        var predictions = await w.Db.OwnerPredictions.AsNoTracking().ToListAsync();
        Assert.Equal(6, predictions.Count);
        Assert.Equal([1_000L, 10_000L, 100_000L], predictions.Where(p => p.Kind == OwnerPredictionKind.B1).Select(p => p.Level).Order());
        Assert.All(predictions, p => Assert.Equal(DataSource.OwnerFixture, p.Source));
        Assert.All(predictions, p => Assert.Equal(Epoch, p.Epoch));
        Assert.All(predictions, p => Assert.Equal(OwnerPlannedLength.Shorts, p.PlannedLength));
        Assert.All(predictions.Where(p => p.Kind == OwnerPredictionKind.B0), p => Assert.Null(p.FormatId));
        var channel = await w.Db.CohortChannels.AsNoTracking().SingleAsync(c => c.ChannelId == OwnerTestWorld.NewChannel);
        Assert.Equal((CohortStatus.Enrolled, DataSource.OwnerFixture, Now, 0), (channel.Status, channel.Source, channel.EnrolledAt!.Value,
            channel.UploadsSeenAtEnrolment!.Value));
        var metadata = await w.Db.CohortChannelMetadata.AsNoTracking().SingleAsync(m => m.CohortChannelId == channel.Id);
        Assert.Equal(("FIXTURE_UUownernew", Now, DataSource.OwnerFixture), (metadata.UploadsPlaylistId, metadata.RefreshedAt, metadata.Source));
        Assert.Equal(6, result.Value!.Predictions.Count);
    }

    // The registration figure is the results page's own row for the current epoch and level, not a copy of a
    // different view; and the stored counts, draws and seed rebuild it exactly.
    [Theory]
    [InlineData(1_000L)]
    [InlineData(10_000L)]
    [InlineData(100_000L)]
    public async Task Register_LockedFigures_MatchTheResultsPage_AndRecomputeFromStoredInputs(long level)
    {
        var (w, format, _) = Seeded();
        using var _w = w;
        await w.RegisterAsync(OwnerTestWorld.NewChannel, format.Id);
        var page = (await new GetFormatPredictorResults.Handler(w.Db, w.Reader)
            .Handle(new GetFormatPredictorResults.Query(level, Epoch), default)).Value!;
        var predictions = await w.Db.OwnerPredictions.AsNoTracking().Where(p => p.Level == level).ToListAsync();
        var b1 = predictions.Single(p => p.Kind == OwnerPredictionKind.B1);
        var b0 = predictions.Single(p => p.Kind == OwnerPredictionKind.B0);

        var row = page.Formats.Single(r => r.FormatId == format.Id).Rates.Headline;
        Assert.Equal((row.Estimate, row.Low, row.High, row.N, row.Successes), (b1.Probability, b1.Low, b1.High, b1.Channels, b1.Successes!.Value));
        Assert.Equal((page.B0.Headline.Estimate, page.B0.Headline.Low, page.B0.Headline.High),
            (b0.Probability, b0.Low, b0.High));

        var inputs = ModelJson.Read<OwnerOddsInputs>(b1.InputsJson);
        var fit = B1Estimator.Fit([.. inputs.Counts.Select(c => new FormatCount(c.Successes, c.Channels))], inputs.Draws!.Value,
            inputs.Seed!.Value);
        var index = inputs.Counts.Select(c => c.FormatId).ToList().IndexOf(format.Id);
        Assert.Equal((b1.Probability, b1.Low, b1.High), (fit.Range(index).Estimate, fit.Range(index).Low, fit.Range(index).High));
        var b0Inputs = ModelJson.Read<OwnerOddsInputs>(b0.InputsJson).Counts.Single();
        var jeffreys = Jeffreys.Interval(b0Inputs.Successes, b0Inputs.Channels);
        Assert.Equal((b0.Low, b0.High), (jeffreys.Low, jeffreys.High));
        Assert.Equal(ModelJson.Hash(b1.OutcomeSettingsJson), b1.OutcomeSettingsHash);
        Assert.Equal(level, ModelJson.Read<OutcomeSettings>(b1.OutcomeSettingsJson).Level);
    }

    [Fact]
    public async Task Register_ChannelThatHasPosted_IsRefused_AndWritesNothing()
    {
        var (w, format, _) = Seeded();
        using var _w = w;
        var before = await w.Db.CohortChannels.CountAsync();

        var result = await w.RegisterAsync(OwnerTestWorld.PostedChannel, format.Id);

        Assert.Equal(ResultFailureType.Conflict, result.FailureType);
        Assert.Equal(OwnerWording.HasPosted, result.Errors[0]);
        Assert.Equal(before, await w.Db.CohortChannels.CountAsync());
        Assert.Empty(await w.Db.OwnerPredictions.ToListAsync());
        Assert.Empty(await w.Db.CohortChannelMetadata.ToListAsync());
    }

    // Q45: with no finished channel in the format in this epoch, B1 would be the other formats' rate.
    [Fact]
    public async Task Register_FormatWithNoFinishedChannel_IsRefused_BeforeAnyYouTubeCall()
    {
        var (w, _, _) = Seeded();
        using var _w = w;
        var empty = ResultsSeed.AddFormat(w.Db, "empty");
        await w.Db.SaveChangesAsync();

        var result = await w.RegisterAsync(OwnerTestWorld.NewChannel, empty.Id);

        Assert.Equal(ResultFailureType.Validation, result.FailureType);
        Assert.Contains("has finished", result.Errors[0], StringComparison.Ordinal);
        Assert.Equal(0, w.Client.Calls);
        Assert.Empty(await w.Db.OwnerPredictions.ToListAsync());
    }

    // Finished channels from an older epoch don't count: the new channel is measured in today's.
    [Fact]
    public async Task Register_FinishedChannelsOnlyInAnOlderEpoch_IsRefused()
    {
        using var w = new OwnerTestWorld();
        var format = ResultsSeed.AddFormat(w.Db, "old");
        ResultsSeed.Enrolled(w.Db, format.Id, [new SeedVideo(true), new SeedVideo(false), new SeedVideo(true)],
            enrolledAt: new DateTimeOffset(2024, 12, 1, 0, 0, 0, TimeSpan.Zero));
        await w.Db.SaveChangesAsync();

        var result = await w.RegisterAsync(OwnerTestWorld.NewChannel, format.Id);

        Assert.Equal(ResultFailureType.Validation, result.FailureType);
    }

    [Fact]
    public async Task Register_ChannelAlreadyInTheStudy_IsRefused()
    {
        var (w, format, _) = Seeded();
        using var _w = w;
        var studied = await w.Db.CohortChannels.AsNoTracking().FirstAsync();

        var result = await w.RegisterAsync(studied.ChannelId, format.Id);

        Assert.Equal(ResultFailureType.Conflict, result.FailureType);
        Assert.Equal(OwnerWording.InStudy, result.Errors[0]);
    }

    [Fact]
    public async Task Register_SameChannelTwice_SecondIsRefused()
    {
        var (w, format, other) = Seeded();
        using var _w = w;
        Assert.True((await w.RegisterAsync(OwnerTestWorld.NewChannel, format.Id)).IsSuccess);

        var again = await w.RegisterAsync(OwnerTestWorld.NewChannel, other.Id);

        Assert.Equal(OwnerWording.AlreadyRegistered, again.Errors[0]);
        Assert.Equal(6, await w.Db.OwnerPredictions.CountAsync());
    }

    // Fixture and real rows never mix (plan section 3).
    [Fact]
    public async Task Register_RealChannelIdOnSyntheticData_IsRefused()
    {
        var (w, format, _) = Seeded();
        using var _w = w;

        var result = await w.RegisterAsync("UCabcdefghijklmnopqrstuv", format.Id);

        Assert.Equal(ResultFailureType.Validation, result.FailureType);
        Assert.Equal(0, w.Client.Calls);
    }

    // On real data, a closed approval gate is the reason to give, before the odds are worked out from data the gate
    // would have kept out (and before the gated channel read refuses with a less useful message).
    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public async Task Register_RealDataWithTheGateClosed_SaysNotApproved_AndCallsNothing(bool enabled, bool approved, bool reference)
    {
        var (w, format, _) = Seeded();
        using var _w = w;
        w.Settings = w.Settings with
        {
            Source = FormatPredictorSource.YouTubeApi, Enabled = enabled, DerivedMetricsApproved = approved,
            HasApprovalReference = reference,
        };

        var result = await w.RegisterAsync("UCabcdefghijklmnopqrstuv", format.Id);

        Assert.Equal(ResultFailureType.Validation, result.FailureType);
        Assert.Equal([OwnerWording.NotApproved], result.Errors);
        Assert.Equal(0, w.Client.Calls);
        Assert.Empty(await w.Db.OwnerPredictions.ToListAsync());
    }

    // Stands in for the unique index on CohortChannels.ChannelId: optionally lets Discovery take the ID first, then
    // refuses the save the way Postgres would.
    private sealed class RefuseOwnerSave(DbContextOptions<ApplicationDbContext> plain, Guid format, bool studyTakesIt)
        : SaveChangesInterceptor
    {
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!eventData.Context!.ChangeTracker.Entries<CohortChannel>().Any(e => e.State == EntityState.Added))
            {
                return result;
            }

            if (studyTakesIt)
            {
                await using var discovery = new ApplicationDbContext(plain);
                discovery.CohortChannels.Add(new CohortChannel
                {
                    ChannelId = OwnerTestWorld.NewChannel, StratumFormatId = format, FirstFoundAt = Now,
                    Status = CohortStatus.Candidate, Source = DataSource.Fixture,
                });
                await discovery.SaveChangesAsync(cancellationToken);
            }

            throw new DbUpdateException("planted refusal");
        }
    }

    // A refused save is a conflict only when the ID really is taken now; any other failure is not disguised as one.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Register_SaveRefused_SaysInStudyOnlyWhenTheIdIsTaken(bool studyTakesIt)
    {
        using var w = new OwnerTestWorld();
        var plain = new DbContextOptionsBuilder<ApplicationDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        Guid format;
        await using (var seed = new ApplicationDbContext(plain))
        {
            format = ResultsSeed.AddFormat(seed, "story").Id;
            ResultsSeed.Channels(seed, format, 3, 8);
            await seed.SaveChangesAsync();
        }

        var options = new DbContextOptionsBuilder<ApplicationDbContext>(plain)
            .AddInterceptors(new RefuseOwnerSave(plain, format, studyTakesIt)).Options;
        await using var db = new ApplicationDbContext(options);
        var handler = new RegisterOwnerChannel.Handler(db, w.Reader, w.Client);
        var command = new RegisterOwnerChannel.Command(OwnerTestWorld.NewChannel, format, OwnerPlannedLength.Long);

        if (studyTakesIt)
        {
            var result = await handler.Handle(command, default);
            Assert.Equal((ResultFailureType.Conflict, OwnerWording.InStudy), (result.FailureType, result.Errors[0]));
        }
        else
        {
            await Assert.ThrowsAsync<DbUpdateException>(() => handler.Handle(command, default));
        }
    }

    [Fact]
    public async Task Register_UnknownChannel_IsRefused_AndWritesNothing()
    {
        var (w, format, _) = Seeded();
        using var _w = w;

        var result = await w.RegisterAsync("FIXTURE_UCnobody", format.Id);

        Assert.Equal(OwnerWording.NotFound, result.Errors[0]);
        Assert.Empty(await w.Db.OwnerPredictions.ToListAsync());
    }
}
