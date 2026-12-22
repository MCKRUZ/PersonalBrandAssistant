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

        // Built on first resolve, which only happens when Source = Fixture and something asks for the data
        // source. Slice 2 (section 08) replaces the placeholder query with the seeded format queries.
        services.AddSingleton(sp => SyntheticWorld.Generate(new SyntheticWorldSpec
        {
            Seed = PublicChannelDataSourceFactory.FixtureWorldSeed,
            Anchor = sp.GetRequiredService<TimeProvider>().GetUtcNow(),
            Queries = ["fixture"],
        }));

        // Scoped: the collector resolves it once per pass inside a scope.
        services.AddScoped<IPublicChannelDataSource>(PublicChannelDataSourceFactory.Create);

        // Retention runs whether or not the feature is enabled.
        services.AddScoped<RetentionSweeper>();
        services.AddScoped<IRetentionHealth, RetentionHealth>();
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
                sp.GetRequiredService<IHostEnvironment>(), TimeZoneInfo.FindSystemTimeZoneById));
        return services;
    }
}
