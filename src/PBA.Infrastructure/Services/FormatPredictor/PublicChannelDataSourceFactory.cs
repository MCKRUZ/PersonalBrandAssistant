using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// The only construction path for <see cref="IPublicChannelDataSource"/>. Fixture: Metered(Fixture).
/// Live (slice 6): Gated(Metered(YouTube)), with the gate outside so an unapproved call reserves nothing.
/// Wrappers are built with new, so nothing unwrapped sits in the container to resolve by mistake.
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
            // Deliberate: the validator already rejects YouTubeApi at startup until slice 6 builds the live client.
            FormatPredictorSource.YouTubeApi =>
                throw new InvalidOperationException("The live YouTube source is not available before slice 6."),
            _ => throw new InvalidOperationException($"Unknown FormatPredictor:Source '{source}'."),
        };
    }
}
