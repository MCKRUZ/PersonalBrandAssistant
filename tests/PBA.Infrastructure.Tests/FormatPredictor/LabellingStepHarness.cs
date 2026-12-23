using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Services.FormatPredictor;

namespace PBA.Infrastructure.Tests.FormatPredictor;

/// <summary>An in-memory world for <see cref="LabellingStep"/>: one active format, one channel, videos with text,
/// and a scripted AI client that records every call.</summary>
internal sealed class LabellingStepHarness
{
    public static readonly DateTimeOffset Start = new(2026, 7, 15, 18, 0, 0, TimeSpan.Zero);

    public InMemoryContextFactory Factory { get; } = new();
    public TestClock Clock { get; } = new(Start);
    public FakeSidecar Sidecar { get; } = new();
    public ListLogger<LabellingStep> Logger { get; } = new();
    public FormatDefinition Format { get; }
    public CohortChannel Channel { get; }

    public LabellingStepHarness(DataSource source = DataSource.YouTubeApi)
    {
        Source = source;
        Format = new FormatDefinition
        {
            Key = "history-documentary", Name = "History documentary", Description = "Narrated history.", IsActive = true,
            CreatedAt = Start.AddDays(-100),
        };
        Channel = new CohortChannel
        {
            ChannelId = Prefix + "UCchannel", StratumFormatId = Format.Id, FirstFoundAt = Start.AddDays(-5),
            Status = CohortStatus.Enrolled, Source = source,
        };
        using var db = Factory.CreateDbContext();
        db.AddRange(Format, Channel);
        db.SaveChanges();
    }

    public DataSource Source { get; }

    private string Prefix => Source == DataSource.Fixture ? "FIXTURE_" : "";

    public FormatPredictorLabellingOptions Labelling { get; set; } = new() { Enabled = true, DelayMs = 0 };

    public bool Approved { get; set; } = true;

    public CohortVideo AddVideo(string name, DateTimeOffset? firstSeenAt = null, bool withText = true,
        VideoTrackingStatus status = VideoTrackingStatus.Tracking, Guid? channelId = null, bool withLength = true)
    {
        var title = withText ? TitleOf(name) : null;
        var video = new CohortVideo
        {
            VideoId = Prefix + name, CohortChannelId = channelId ?? Channel.Id, FirstSeenAt = firstSeenAt ?? Start.AddDays(-1),
            Status = status, LikelyShort = false, Source = Source,
        };
        using var db = Factory.CreateDbContext();
        db.CohortVideos.Add(video);
        if (title is not null)
        {
            db.CohortVideoText.Add(new CohortVideoText { CohortVideoId = video.Id, Title = title, RefreshedAt = Start, Source = Source });
        }

        if (withLength)
        {
            db.CohortVideoMetadata.Add(new CohortVideoMetadata
            {
                CohortVideoId = video.Id, DurationSeconds = 480, PublishedAt = Start.AddDays(-2), RefreshedAt = Start, Source = Source,
            });
        }

        db.SaveChanges();
        return video;
    }

    public void Seed(params object[] rows)
    {
        using var db = Factory.CreateDbContext();
        db.AddRange(rows);
        db.SaveChanges();
    }

    public FormatPredictorOptions Options() => new()
    {
        Source = (FormatPredictorSource)Source, DerivedMetricsApproved = Approved,
        ApprovalReference = Approved ? "ref" : null, Labelling = Labelling,
    };

    public async Task<LabellingRunResult> RunAsync(SaveChangesInterceptor? interceptor = null)
    {
        await using var db = interceptor is null ? Factory.CreateDbContext() : Factory.CreateDbContext(b => b.AddInterceptors(interceptor));
        var step = new LabellingStep(db, new TestOptionsMonitor<FormatPredictorOptions>(Options()), new FixtureVideoLabeller(),
            new LlmVideoLabeller(Sidecar), Clock, Logger);
        return await step.RunAsync(default);
    }

    public List<VideoLabel> Labels()
    {
        using var db = Factory.CreateDbContext();
        return db.VideoLabels.AsNoTracking().ToList();
    }

    public VideoLabel LabelOf(CohortVideo video, string version = "v1") => Labels().Single(l => l.CohortVideoId == video.Id && l.LabellerVersion == version);

    public int CallRows()
    {
        using var db = Factory.CreateDbContext();
        return db.LabellingCalls.Count();
    }

    /// <summary>Each video's title is unique, so a call can be traced to its video.</summary>
    public static string TitleOf(string name) => $"Title of {name}";

    public int CallsFor(string name) =>
        Sidecar.UserMessages.Count(m => m.Contains("title: " + TitleOf(name) + Environment.NewLine, StringComparison.Ordinal));

    public static string Reply(string format = "history-documentary", string story = "Explainer") =>
        $"{{\"format\":\"{format}\",\"storyType\":\"{story}\"}}";
}

/// <summary>Records each call's user message; answers with <see cref="Handler"/>, by default a valid label.</summary>
internal sealed class FakeSidecar : ISidecarClient
{
    public List<string> UserMessages { get; } = [];

    public Func<string, Task<string>> Handler { get; set; } = _ => Task.FromResult(LabellingStepHarness.Reply());

    public Task<string> SendPromptAsync(string systemPrompt, string userPrompt, string? model, double? temperature, CancellationToken ct = default)
    {
        UserMessages.Add(userPrompt);
        return Handler(userPrompt);
    }

    public Task<string> SendPromptAsync(string systemPrompt, string userPrompt, string? model = null, CancellationToken ct = default) =>
        SendPromptAsync(systemPrompt, userPrompt, model, null, ct);

    public Task<IReadOnlyList<float[]>> EmbedAsync(IReadOnlyList<string> inputs, string? model = null, CancellationToken ct = default) =>
        throw new NotSupportedException();

    public IAsyncEnumerable<string> StreamPromptAsync(Guid contentId, string systemPrompt, string userPrompt, CancellationToken ct = default) =>
        throw new NotSupportedException();
}

/// <summary>Fails a save chosen by <see cref="Predicate"/>.</summary>
internal sealed class FailingSave(Func<DbContext, bool> predicate) : SaveChangesInterceptor
{
    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
        predicate(eventData.Context!) ? throw new InvalidOperationException("save failed") : ValueTask.FromResult(result);
}
