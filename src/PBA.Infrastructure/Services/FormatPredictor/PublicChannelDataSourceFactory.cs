using Google.Apis.YouTube.v3;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// The only construction path for <see cref="IPublicChannelDataSource"/>. Fixture: Metered(Fixture).
/// Live: Gated(RetryTransient(Metered(YouTube))). The gate is outside, so an unapproved call reserves nothing
/// and sends nothing; the retry is inside it and outside the meter, so each try is metered. Wrappers and the
/// client are built with new, so nothing unwrapped sits in the container to resolve by mistake; the container
/// holds only the client's YouTubeService, under a key.
/// </summary>
internal static class PublicChannelDataSourceFactory
{
    /// <summary>Fixed seed for the fixture world used by a running app (tests build their own).</summary>
    public const int FixtureWorldSeed = 20261222;

    public static IPublicChannelDataSource Create(IServiceProvider sp)
    {
        var source = sp.GetRequiredService<IOptionsMonitor<FormatPredictorOptions>>().CurrentValue.Source;
        return source switch
        {
            FormatPredictorSource.Fixture => new MeteredPublicChannelDataSource(
                new FixturePublicChannelDataSource(sp.GetRequiredService<SyntheticWorld>(), sp.GetRequiredService<TimeProvider>()),
                sp.GetRequiredService<IQuotaGuard>(),
                sp.GetRequiredService<PerMinutePacer>(),
                sp.GetRequiredService<ILogger<MeteredPublicChannelDataSource>>(),
                sp.GetRequiredService<CollectorStepContext>()),
            FormatPredictorSource.YouTubeApi => new ApprovalGatedPublicChannelDataSource(
                new RetryTransientPublicChannelDataSource(new MeteredPublicChannelDataSource(
                    new YouTubePublicChannelDataSource(
                        sp.GetRequiredKeyedService<YouTubeService>(YouTubePublicChannelDataSource.ServiceKey),
                        sp.GetRequiredService<ILogger<YouTubePublicChannelDataSource>>()),
                    sp.GetRequiredService<IQuotaGuard>(),
                    sp.GetRequiredService<PerMinutePacer>(),
                    sp.GetRequiredService<ILogger<MeteredPublicChannelDataSource>>(),
                    sp.GetRequiredService<CollectorStepContext>())),
                sp.GetRequiredService<IOptionsMonitor<FormatPredictorOptions>>()),
            _ => throw new InvalidOperationException($"Unknown FormatPredictor:Source '{source}'."),
        };
    }
}
