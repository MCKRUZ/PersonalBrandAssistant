using System.Net.Http.Headers;
using Amazon.S3;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Enums;
using PBA.Infrastructure.Configuration;
using PBA.Infrastructure.Connectors;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Media;
using PBA.Infrastructure.Publishing;
using PBA.Infrastructure.Seeding;
using PBA.Infrastructure.Security;
using PBA.Infrastructure.Security.OAuthProviders;
using PBA.Infrastructure.Services;
using PBA.Infrastructure.Transformers;
using Npgsql;
using Pgvector.EntityFrameworkCore;

namespace PBA.Infrastructure;

public static partial class DependencyInjection
{
    public static IServiceCollection AddInfrastructureDependencies(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("DefaultConnection");
        var dataSourceBuilder = new Npgsql.NpgsqlDataSourceBuilder(connectionString);
        dataSourceBuilder.EnableDynamicJson();
        dataSourceBuilder.UseVector(); // pgvector type mapping at the Npgsql data-source level
        var dataSource = dataSourceBuilder.Build();

        void ConfigureDb(DbContextOptionsBuilder options) =>
            options.UseNpgsql(
                dataSource,
                npgsql => npgsql
                    .UseVector()
                    .MigrationsAssembly(typeof(ApplicationDbContext).Assembly.FullName));

        // The context stays scoped. Its options are singleton so the singleton factory below (used only by
        // the Format Predictor's quota guard, which commits its ledger through its own context) never
        // depends on a scoped service. Options are immutable and built over the singleton data source.
        services.AddDbContext<ApplicationDbContext>(ConfigureDb, optionsLifetime: ServiceLifetime.Singleton);
        services.AddDbContextFactory<ApplicationDbContext>(ConfigureDb);

        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<ApplicationDbContext>());

        services.AddHttpClient();

        services.Configure<SourcePollingOptions>(configuration.GetSection(SourcePollingOptions.SectionName));
        services.AddHttpClient<RssFeedReader>(client =>
        {
            // Many feeds (blogs.windows.com, news.microsoft.com, Ars, etc.) 403 a default/bot
            // User-Agent. Present a browser-like UA so RSS fetches aren't blocked.
            client.DefaultRequestHeaders.UserAgent.ParseAdd(
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
                "(KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36");
        });
        services.AddScoped<IRssFeedReader, RssFeedReader>();

        // Keyed source scrapers (one per IdeaSourceType). SourcePollingService dispatches by type.
        services.Configure<HackerNewsOptions>(configuration.GetSection(HackerNewsOptions.SectionName));
        services.Configure<GitHubScraperOptions>(configuration.GetSection(GitHubScraperOptions.SectionName));

        services.AddScoped<PBA.Infrastructure.Services.Scrapers.RssScraper>();
        services.AddKeyedScoped<ISourceScraper>(IdeaSourceType.RSS,
            (sp, _) => sp.GetRequiredService<PBA.Infrastructure.Services.Scrapers.RssScraper>());
        services.AddHttpClient<PBA.Infrastructure.Services.Scrapers.HackerNewsScraper>();
        services.AddKeyedScoped<ISourceScraper>(IdeaSourceType.HackerNews,
            (sp, _) => sp.GetRequiredService<PBA.Infrastructure.Services.Scrapers.HackerNewsScraper>());
        services.AddHttpClient<PBA.Infrastructure.Services.Scrapers.GitHubScraper>(client =>
        {
            client.BaseAddress = new Uri("https://api.github.com");
        });
        services.AddKeyedScoped<ISourceScraper>(IdeaSourceType.GitHub,
            (sp, _) => sp.GetRequiredService<PBA.Infrastructure.Services.Scrapers.GitHubScraper>());

        services.AddHostedService<SourcePollingService>();

        services.Configure<SidecarOptions>(configuration.GetSection(SidecarOptions.SectionName));
        services.AddSingleton<IProcessRunner, ProcessRunner>();
        // Drafting routes through OpenRouter (fast, length-controllable) instead of the
        // agentic claude CLI. ProcessRunner/SidecarClient stay registered as a fallback.
        services.Configure<OpenRouterOptions>(configuration.GetSection(OpenRouterOptions.SectionName));
        services.AddHttpClient<ISidecarClient, OpenRouterClient>();
        services.AddHostedService<AiConnectionsService>();

        // Brand-anchored feed ranking: embedding model + runtime-tunable ranking thresholds.
        services.Configure<EmbeddingOptions>(configuration.GetSection(EmbeddingOptions.SectionName));
        services.Configure<RankingOptions>(configuration.GetSection(RankingOptions.SectionName));

        // AI News Radar (Horizon-inspired): scoring -> clustering -> daily digest.
        services.Configure<IdeaScoringOptions>(configuration.GetSection(IdeaScoringOptions.SectionName));
        services.Configure<ClusteringOptions>(configuration.GetSection(ClusteringOptions.SectionName));
        services.Configure<DigestOptions>(configuration.GetSection(DigestOptions.SectionName));

        services.AddScoped<IIdeaAnalyzer, PBA.Infrastructure.Services.Radar.IdeaAnalyzer>();
        services.AddScoped<PBA.Infrastructure.Services.Radar.IdeaEmbeddingService>();
        services.AddScoped<IDigestWriter, PBA.Infrastructure.Services.Radar.DigestWriter>();

        services.Configure<ChannelAnalyticsOptions>(configuration.GetSection(ChannelAnalyticsOptions.SectionName));
        services.AddFormatPredictorDependencies(configuration);

        services.AddHostedService<PBA.Infrastructure.Services.Radar.IdeaScoringService>();
        services.AddScoped<PBA.Infrastructure.Services.Radar.StoryMerger>();
        services.AddHostedService<PBA.Infrastructure.Services.Radar.IdeaDedupService>();
        services.AddHostedService<PBA.Infrastructure.Services.Radar.DigestService>();
        services.AddHostedService<PBA.Infrastructure.Services.Analytics.ChannelMetricPollingService>();
        // Deletes YouTube data 25 days after consent lapses on Google's side (Developer Policies III.D.2).
        services.AddHostedService<YouTubeConsentMonitor>();

        // AI News Radar Phase 2: external delivery (email + Discord) + instant high-score alerts.
        services.Configure<DigestDeliveryOptions>(configuration.GetSection(DigestDeliveryOptions.SectionName));
        services.AddScoped<IDigestDeliverySender, PBA.Infrastructure.Services.Radar.Delivery.EmailDigestSender>();
        services.AddHttpClient<PBA.Infrastructure.Services.Radar.Delivery.DiscordDigestSender>();
        services.AddScoped<IDigestDeliverySender>(sp =>
            sp.GetRequiredService<PBA.Infrastructure.Services.Radar.Delivery.DiscordDigestSender>());
        services.AddScoped<IDeliveryDispatcher, PBA.Infrastructure.Services.Radar.Delivery.DeliveryDispatcher>();
        services.AddHostedService<PBA.Infrastructure.Services.Radar.HighScoreAlertService>();

        services.Configure<BlogConnectorOptions>(configuration.GetSection(BlogConnectorOptions.SectionName));

        services.AddScoped<IContentPublisher, ContentPublisher>();
        services.AddScoped<IContentScheduler, HangfireContentScheduler>();
        services.AddHostedService<ScheduledPublishReconciler>();

        services.AddPublishingDependencies(configuration);

        services.AddScoped<IFeedSeedService, FeedSeedService>();
        services.AddScoped<IIdeaSourceSeedService, IdeaSourceSeedService>();
        services.AddScoped<IBrandRankingProfileSeedService, BrandRankingProfileSeedService>();

        services.Configure<GoogleAnalyticsOptions>(
            configuration.GetSection(GoogleAnalyticsOptions.SectionName));
        services.AddSingleton<IGa4Client, PBA.Infrastructure.Services.Analytics.Ga4Client>();
        services.AddSingleton<ISearchConsoleClient, PBA.Infrastructure.Services.Analytics.SearchConsoleClient>();
        services.AddScoped<IGoogleAnalyticsService, PBA.Infrastructure.Services.Analytics.GoogleAnalyticsService>();

        // Channel analytics thin clients (SDK/HTTP seams) + keyed per-platform facades.
        services.AddScoped<IYouTubeApiClient, PBA.Infrastructure.Services.Analytics.YouTubeApiClient>();
        services.AddHttpClient<IInstagramGraphClient, PBA.Infrastructure.Services.Analytics.InstagramGraphClient>(
            client => client.BaseAddress = new Uri("https://graph.instagram.com/"));
        services.AddHttpClient<ITikTokDisplayClient, PBA.Infrastructure.Services.Analytics.TikTokDisplayClient>(
            client => client.BaseAddress = new Uri("https://open.tiktokapis.com/"));

        services.AddKeyedScoped<IChannelAnalyticsService,
            PBA.Infrastructure.Services.Analytics.YouTubeAnalyticsService>(Platform.YouTube);
        services.AddKeyedScoped<IChannelAnalyticsService,
            PBA.Infrastructure.Services.Analytics.InstagramAnalyticsService>(Platform.Instagram);
        services.AddKeyedScoped<IChannelAnalyticsService,
            PBA.Infrastructure.Services.Analytics.TikTokAnalyticsService>(Platform.TikTok);

        return services;
    }

    internal static IServiceCollection AddPublishingDependencies(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // Options
        services.Configure<EncryptionOptions>(configuration.GetSection(EncryptionOptions.SectionName));
        services.Configure<MediumOptions>(configuration.GetSection(MediumOptions.SectionName));
        services.Configure<SubstackOptions>(configuration.GetSection(SubstackOptions.SectionName));
        services.Configure<LinkedInOptions>(configuration.GetSection(LinkedInOptions.SectionName));
        services.Configure<TwitterOptions>(configuration.GetSection(TwitterOptions.SectionName));
        services.Configure<YouTubeOAuthOptions>(configuration.GetSection(YouTubeOAuthOptions.SectionName));
        services.Configure<InstagramOAuthOptions>(configuration.GetSection(InstagramOAuthOptions.SectionName));
        services.Configure<TikTokOAuthOptions>(configuration.GetSection(TikTokOAuthOptions.SectionName));
        services.Configure<TransformerOptions>(configuration.GetSection(TransformerOptions.SectionName));
        services.Configure<ComfyUiOptions>(configuration.GetSection(ComfyUiOptions.SectionName));
        services.Configure<BufferOptions>(configuration.GetSection(BufferOptions.SectionName));
        services.Configure<InstagramPublishingOptions>(
            configuration.GetSection(InstagramPublishingOptions.SectionName));
        services.Configure<YouTubePublishingOptions>(
            configuration.GetSection(YouTubePublishingOptions.SectionName));
        services.Configure<R2Options>(configuration.GetSection(R2Options.SectionName));

        // Security
        services.AddSingleton<ITokenEncryptor, TokenEncryptor>();
        services.AddScoped<IOAuthService, OAuthService>();

        // On-demand token freshness for callers hitting a live API now — analytics reads and the
        // Instagram publish path, which use separately-scoped credentials for the same platform.
        services.AddScoped<IPlatformTokenProvider, PlatformTokenProvider>();

        // Keyed OAuth providers (resolved by the OAuthService coordinator)
        services.AddKeyedScoped<IOAuthProvider, LinkedInOAuthProvider>(Platform.LinkedIn);
        services.AddKeyedScoped<IOAuthProvider, TwitterOAuthProvider>(Platform.Twitter);
        services.AddKeyedScoped<IOAuthProvider, YouTubeOAuthProvider>(Platform.YouTube);
        // Disconnect revokes with Google through the same provider instance the connection uses.
        services.AddScoped<IYouTubeDisconnector>(sp => ActivatorUtilities.CreateInstance<YouTubeDisconnector>(
            sp, (ITokenRevoker)sp.GetRequiredKeyedService<IOAuthProvider>(Platform.YouTube)));
        services.AddScoped(sp => ActivatorUtilities.CreateInstance<YouTubeConsentCheck>(
            sp, sp.GetRequiredKeyedService<IOAuthProvider>(Platform.YouTube)));
        services.AddKeyedScoped<IOAuthProvider, InstagramOAuthProvider>(Platform.Instagram);
        services.AddKeyedScoped<IOAuthProvider, TikTokOAuthProvider>(Platform.TikTok);

        // Content transformation
        services.AddScoped<IContentTransformer, ContentTransformer>();

        // Keyed connectors
        services.AddKeyedScoped<IPlatformConnector, BlogConnector>(Platform.Blog);
        // Medium, LinkedIn, Twitter and Substack each have an AddHttpClient<T> below that sets their
        // BaseAddress, so they go through the typed-client factory for the reason given for Buffer.
        services.AddKeyedScoped<IPlatformConnector>(Platform.Medium,
            (sp, _) => sp.GetRequiredService<MediumConnector>());
        services.AddKeyedScoped<IPlatformConnector>(Platform.LinkedIn,
            (sp, _) => sp.GetRequiredService<LinkedInConnector>());
        services.AddKeyedScoped<IPlatformConnector>(Platform.Twitter,
            (sp, _) => sp.GetRequiredService<TwitterConnector>());
        services.AddKeyedScoped<IPlatformConnector>(Platform.Substack,
            (sp, _) => sp.GetRequiredService<SubstackConnector>());
        // Resolved through the typed-client factory, NOT as a plain keyed type. AddHttpClient<BufferConnector>
        // below sets BaseAddress on the client it builds; a plain keyed registration constructs the
        // connector straight from the container instead, handing it an unconfigured HttpClient — every
        // Buffer call then throws "An invalid request URI was provided". That made TikTok publishing
        // impossible through ContentPublisher while working fine from a hand-built connector.
        services.AddKeyedScoped<IPlatformConnector>(Platform.TikTok,
            (sp, _) => sp.GetRequiredService<BufferConnector>());
        // Same typed-client caveat as Buffer above: resolved through the factory so the connector
        // gets the HttpClient configured by AddHttpClient<InstagramConnector>, not a bare one.
        services.AddKeyedScoped<IPlatformConnector>(Platform.Instagram,
            (sp, _) => sp.GetRequiredService<InstagramConnector>());
        // Same typed-client caveat again: the YouTube connector's HttpClient is used only to pull a
        // staged clip back down from R2, but it still has to be the configured one.
        services.AddKeyedScoped<IPlatformConnector>(Platform.YouTube,
            (sp, _) => sp.GetRequiredService<YouTubeConnector>());

        // Keyed formatters
        // Who holds a clip until its slot, and when it is handed over. Lives here rather than with
        // the general infrastructure registrations because every answer comes from a connector.
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<IPlatformCapabilityReader, PlatformCapabilityReader>();
        services.AddScoped<IHandoverPlanner, HandoverPlanner>();
        // Only YouTube rations handovers; the planner treats a platform with no pacer as unrationed.
        services.AddKeyedScoped<IUploadPacer, YouTubeUploadPacer>(Platform.YouTube);

        services.AddKeyedScoped<IPlatformFormatter, BlogFormatter>(Platform.Blog);
        services.AddKeyedScoped<IPlatformFormatter, MediumFormatter>(Platform.Medium);
        services.AddKeyedScoped<IPlatformFormatter, LinkedInFormatter>(Platform.LinkedIn);
        services.AddKeyedScoped<IPlatformFormatter, TwitterFormatter>(Platform.Twitter);
        services.AddKeyedScoped<IPlatformFormatter, SubstackFormatter>(Platform.Substack);
        services.AddKeyedScoped<IPlatformFormatter, TikTokFormatter>(Platform.TikTok);
        services.AddKeyedScoped<IPlatformFormatter, InstagramFormatter>(Platform.Instagram);
        services.AddKeyedScoped<IPlatformFormatter, YouTubeFormatter>(Platform.YouTube);

        // TikTok-via-Buffer media hosting: videos are uploaded to R2 and served to Buffer from the
        // bucket's public custom domain (Buffer fetches media by URL, never raw bytes, and HEAD-probes
        // it first — so the URL is public and unsigned, not presigned).
        // Wrapped in Lazy so the client is built on first upload, not on first resolve. It validates
        // its endpoint in the constructor, and R2MediaHost is now reachable from ContentPublisher —
        // so an eager registration lets a missing bucket setting break every publish, blog included.
        services.AddSingleton(sp => new Lazy<IAmazonS3>(() => sp.GetRequiredService<IAmazonS3>()));
        services.AddSingleton<IAmazonS3>(sp =>
        {
            var r2 = sp.GetRequiredService<IOptionsMonitor<R2Options>>().CurrentValue;
            var config = new AmazonS3Config
            {
                ServiceURL = r2.Endpoint,
                ForcePathStyle = true,
                // R2's canonical SigV4 region is "auto". Match the proven boto3 IG-lane config.
                AuthenticationRegion = "auto"
            };
            return new AmazonS3Client(
                new Amazon.Runtime.BasicAWSCredentials(r2.AccessKeyId, r2.SecretAccessKey), config);
        });
        services.AddScoped<IMediaHost, R2MediaHost>();

        // HttpClient factories
        services.AddHttpClient<MediumConnector>(client =>
        {
            client.BaseAddress = new Uri("https://api.medium.com");
            client.DefaultRequestHeaders.Accept.Add(
                new MediaTypeWithQualityHeaderValue("application/json"));
            client.DefaultRequestHeaders.Add("Accept-Charset", "utf-8");
        });

        services.AddHttpClient<LinkedInConnector>(client =>
        {
            client.BaseAddress = new Uri("https://api.linkedin.com");
            client.DefaultRequestHeaders.Accept.Add(
                new MediaTypeWithQualityHeaderValue("application/json"));
        })
        .AddStandardResilienceHandler(o =>
        {
            // NEVER retry, for the same reason as Buffer below: /rest/posts creates a public post and
            // takes no dedup key. The lookups and upload steps lose their retries too, which only
            // turns a passing fault into a failure the caller can repeat deliberately.
            o.Retry.ShouldHandle = _ => ValueTask.FromResult(false);

            // Longer than the 10s default, so a slow success is waited for instead of being reported
            // as a failure. The video bytes do not go through this client.
            o.AttemptTimeout.Timeout = TimeSpan.FromSeconds(60);
            o.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(90);
            // The handler requires SamplingDuration >= 2x AttemptTimeout.
            o.CircuitBreaker.SamplingDuration = TimeSpan.FromMinutes(2);
        });

        services.AddHttpClient<TwitterConnector>(client =>
        {
            client.BaseAddress = new Uri("https://api.x.com");
            client.DefaultRequestHeaders.Accept.Add(
                new MediaTypeWithQualityHeaderValue("application/json"));
        });

        services.AddHttpClient<SubstackConnector>((sp, client) =>
        {
            var options = sp.GetRequiredService<IOptionsMonitor<SubstackOptions>>().CurrentValue;
            var slug = string.IsNullOrEmpty(options.PublicationSlug) ? "default" : options.PublicationSlug;
            client.BaseAddress = new Uri($"https://{slug}.substack.com");
            client.DefaultRequestHeaders.Accept.Add(
                new MediaTypeWithQualityHeaderValue("application/json"));
        });

        services.AddHttpClient<BufferConnector>(client =>
        {
            client.BaseAddress = new Uri("https://api.buffer.com");
            // Must exceed the resilience pipeline's total timeout below, or HttpClient cancels first.
            client.Timeout = TimeSpan.FromMinutes(5);
            client.DefaultRequestHeaders.Accept.Add(
                new MediaTypeWithQualityHeaderValue("application/json"));
        })
        .AddStandardResilienceHandler(o =>
        {
            // NEVER retry. createPost is not idempotent and Buffer has no request-dedup key, so a
            // retried mutation posts again. The default handler retried a createPost that had in
            // fact succeeded but answered slowly, and published the same clip to TikTok three times
            // (2026-08-03). A duplicate public post is far worse than a failed one: the caller can
            // retry a failure deliberately, but cannot un-publish.
            // This also disables retries for the two read queries, which is an acceptable trade —
            // they are cheap for the caller to repeat.
            o.Retry.ShouldHandle = _ => ValueTask.FromResult(false);

            // createPost carries a video asset and Buffer validates the media URL before accepting,
            // so it routinely runs past the 30s default that caused the timeout in the first place.
            o.AttemptTimeout.Timeout = TimeSpan.FromMinutes(2);
            o.TotalRequestTimeout.Timeout = TimeSpan.FromMinutes(3);
            // The handler requires SamplingDuration >= 2x AttemptTimeout.
            o.CircuitBreaker.SamplingDuration = TimeSpan.FromMinutes(4);
        });

        services.AddHttpClient<InstagramConnector>(client =>
        {
            // No BaseAddress: every call is an absolute URL built from InstagramPublishingOptions.
            // GraphBase, so the API version is configurable without a code change.
            client.Timeout = TimeSpan.FromMinutes(2);
        })
        .AddStandardResilienceHandler(o =>
        {
            // NEVER retry, for the same reason as Buffer above. /media_publish is not idempotent and
            // carries no dedup key: a retry after a slow-but-successful call publishes the Reel a
            // second time, and a duplicate public post cannot be undone. The container polls are
            // GETs and safe to repeat, but they are cheap to repeat deliberately — not worth
            // enabling retries on the one call that must never repeat.
            o.Retry.ShouldHandle = _ => ValueTask.FromResult(false);

            // Meta fetches the video asynchronously, so no single call here waits on transcoding —
            // the long wait is the poll loop, which is many short calls rather than one long one.
            o.AttemptTimeout.Timeout = TimeSpan.FromSeconds(60);
            o.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(90);
            // The handler requires SamplingDuration >= 2x AttemptTimeout.
            o.CircuitBreaker.SamplingDuration = TimeSpan.FromMinutes(2);
        });

        services.AddHttpClient<YouTubeConnector>(client =>
        {
            // This client only pulls a staged clip back down from R2 — the upload itself goes
            // through Google's own client. A whole video over one request, so the timeout is the
            // download's, not an API call's.
            client.Timeout = TimeSpan.FromMinutes(5);
        })
        .AddStandardResilienceHandler(o =>
        {
            // Retries are safe on this client (a GET of a staged object) but pointless to tune:
            // the expensive, non-idempotent part — videos.insert — does not go through it. Left at
            // defaults deliberately rather than copied from the lanes above, where the no-retry rule
            // is protecting a publish call that this client never makes.
            o.AttemptTimeout.Timeout = TimeSpan.FromMinutes(2);
            o.TotalRequestTimeout.Timeout = TimeSpan.FromMinutes(4);
            o.CircuitBreaker.SamplingDuration = TimeSpan.FromMinutes(4);
        });

        // Hero image generation via self-hosted ComfyUI (BaseAddress is per-request from options)
        services.AddHttpClient<IHeroImageGenerator, ComfyUiHeroImageGenerator>();

        // Retry handler
        services.AddScoped<IPublishRetryHandler, PublishRetryHandler>();
        services.AddSingleton<IPublishActivity, PublishActivity>();

        // Pure static-site index weaver (no IO; safe as a singleton)
        services.AddSingleton<IBlogIndexUpdater, BlogIndexUpdater>();

        return services;
    }
}
