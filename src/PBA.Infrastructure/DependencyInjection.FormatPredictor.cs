using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using PBA.Application.Common.Interfaces;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Services.FormatPredictor;

namespace PBA.Infrastructure;

// Format Predictor registrations, kept apart so DependencyInjection.cs stays under 400 lines.
public static partial class DependencyInjection
{
    /// <summary>
    /// Registers the Format Predictor: options (validated on start), the singleton quota guard, the fixture
    /// world, the single factory-built <see cref="IPublicChannelDataSource"/>, and retention. Requires
    /// IDbContextFactory&lt;ApplicationDbContext&gt; and TimeProvider, both registered by
    /// AddInfrastructureDependencies (the factory beside AddDbContext).
    /// </summary>
    public static IServiceCollection AddFormatPredictorDependencies(
        this IServiceCollection services, IConfiguration configuration)
    {
        services.AddFormatPredictorOptions(configuration);
        services.AddSingleton<IQuotaGuard, QuotaGuard>();

        // Singleton: the per-minute window spans passes.
        services.AddSingleton<PerMinutePacer>();

        // Built on first resolve, which only happens when Source = Fixture and a collector pass asks for the
        // data source. Its channels answer the seeded format queries, ten per distinct query, so every
        // stratum can find candidates in fixture mode.
        services.AddSingleton(sp =>
        {
            var queries = sp.GetRequiredService<IFormatDefinitionSource>().Load()
                .SelectMany(f => f.SearchQueries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            return SyntheticWorld.Generate(new SyntheticWorldSpec
            {
                Seed = PublicChannelDataSourceFactory.FixtureWorldSeed,
                Anchor = sp.GetRequiredService<TimeProvider>().GetUtcNow(),
                Queries = queries,
                ChannelCount = 10 * queries.Count,
            });
        });

        // Scoped: the collector resolves it once per pass inside a scope.
        services.AddScoped<IPublicChannelDataSource>(PublicChannelDataSourceFactory.Create);

        // The live client's one YouTubeService, built on first resolve, which only the YouTubeApi source does.
        // The HTTP factory is looked up under the client's own private key, so no factory registered for anything
        // else can change this client's pipeline. Production registers none; a test registers one to fake HTTP.
        services.AddKeyedSingleton(YouTubePublicChannelDataSource.ServiceKey, (sp, _) =>
            YouTubePublicChannelDataSource.CreateService(
                configuration[YouTubePublicChannelDataSource.ApiKeySetting] ?? "",
                sp.GetKeyedService<Google.Apis.Http.IHttpClientFactory>(YouTubePublicChannelDataSource.ServiceKey),
                YouTubePublicChannelDataSource.DefaultTimeout));

        // Collector steps run in this order within each pass: the owner's tracking, existence sweep and scoring
        // (slice 8 plan, 4.2: a few units, before discovery spends the shared quota), then discovery, tracking,
        // existence sweep, enrolment, labelling, modelling.
        services.AddScoped<VideoSettler>();
        services.AddScoped<ChannelVanishRule>();
        services.AddScoped<TrackingStep>();
        services.AddScoped<ExistenceSweepStep>();
        services.AddScoped<ICollectorStep, OwnerTrackingStep>();
        services.AddScoped<ICollectorStep, OwnerExistenceSweepStep>();
        services.AddScoped<ICollectorStep, OwnerScoringStep>();
        services.AddScoped<ICollectorStep, DiscoveryStep>();
        services.AddScoped<ICollectorStep>(sp => sp.GetRequiredService<TrackingStep>());
        services.AddScoped<ICollectorStep>(sp => sp.GetRequiredService<ExistenceSweepStep>());
        services.AddScoped<EnrolmentHistoryReader>();
        services.AddScoped<EnrolmentEvaluator>();
        services.AddScoped<ICollectorStep>(sp => sp.GetRequiredService<EnrolmentEvaluator>());
        // Keyed, so a test can give fixture runs a labeller with a known answer; production always uses this one.
        services.AddKeyedSingleton<IVideoLabeller, FixtureVideoLabeller>(LabellingStep.FixtureModel);
        services.AddScoped<LlmVideoLabeller>();
        services.AddScoped<LabellingStep>();
        services.AddScoped<ICollectorStep>(sp => sp.GetRequiredService<LabellingStep>());
        services.AddScoped<ICollectorStep, ModellingStep>();
        services.AddSingleton<CollectorPassStore>();
        services.AddScoped<CollectorStepContext>();
        services.AddHostedService<FormatPredictorCollectorService>();

        // Retention runs whether or not the feature is enabled.
        services.AddScoped<RetentionSweeper>();
        services.AddScoped<IRetentionHealth, RetentionHealth>();
        services.AddSingleton<IFormatPredictorSettingsReader, FormatPredictorSettingsReader>();
        services.AddSingleton<IFormatDefinitionSource, JsonFormatDefinitionSource>();
        services.AddScoped<IFormatDefinitionSeedService, FormatDefinitionSeedService>();
        services.AddHostedService<FormatPredictorRetentionService>();
        return services;
    }

    /// <summary>Binds FormatPredictor settings and validates them at startup: a bad value stops the app.</summary>
    public static IServiceCollection AddFormatPredictorOptions(
        this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<FormatPredictorOptions>()
            .Bind(configuration.GetSection(FormatPredictorOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<FormatPredictorOptions>>(sp =>
            new FormatPredictorOptionsValidator(
                sp.GetRequiredService<IHostEnvironment>(), TimeZoneInfo.FindSystemTimeZoneById,
                () => configuration[YouTubePublicChannelDataSource.ApiKeySetting]));
        return services;
    }
}
