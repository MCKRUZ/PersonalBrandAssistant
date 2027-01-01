using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Moq;
using PBA.Application.Common.Interfaces;
using PBA.Infrastructure.Data;

namespace PBA.Api.Tests;

public class TestWebApplicationFactory : WebApplicationFactory<Program>
{
    private readonly string _dbName = "TestDb_" + Guid.NewGuid();

    // Exposed so endpoint tests can verify what the OAuth endpoints pass to the service (e.g. the purpose).
    public Mock<IOAuthService> OAuthServiceMock { get; } = new();
    public Mock<IPublishRetryHandler> RetryHandlerMock { get; } = new();

    // Exposed so endpoint tests can control what a YouTube disconnect reports without calling Google.
    public Mock<IYouTubeDisconnector> YouTubeDisconnectorMock { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureServices(services =>
        {
            var descriptorsToRemove = services
                .Where(d =>
                    d.ServiceType == typeof(DbContextOptions<ApplicationDbContext>) ||
                    d.ServiceType == typeof(DbContextOptions) ||
                    d.ServiceType == typeof(ApplicationDbContext) ||
                    d.ServiceType == typeof(IAppDbContext) ||
                    d.ServiceType.FullName?.StartsWith("Microsoft.EntityFrameworkCore") == true ||
                    d.ImplementationType?.Assembly.FullName?.Contains("Npgsql") == true ||
                    d.ServiceType.FullName?.Contains("Hangfire") == true ||
                    d.ImplementationType?.FullName?.Contains("Hangfire") == true ||
                    d.ImplementationFactory?.Method.DeclaringType?.FullName?.Contains("Hangfire") == true ||
                    d.ImplementationType?.FullName?.Contains("ScheduledPublishReconciler") == true ||
                    // Poller must not start / hit external APIs during integration tests (M4 isolation).
                    d.ImplementationType?.FullName?.Contains("ChannelMetricPollingService") == true ||
                    d.ImplementationType?.FullName?.Contains("YouTubeConsentMonitor") == true ||
                    // The R2 client validates its endpoint AT CONSTRUCTION and throws without one, so
                    // merely resolving the publishing graph fails a test host that has no bucket
                    // configured — and the error names AWS, not the route that was actually being hit.
                    d.ServiceType.FullName?.Contains("Amazon") == true)
                .ToList();

            foreach (var d in descriptorsToRemove)
                services.Remove(d);

            // Registered as production registers it (Infrastructure DependencyInjection): a scoped context over
            // singleton options, plus the factory that the Format Predictor's quota guard and pass store use. The
            // collector's background service takes the pass store in its constructor, so without the factory the
            // host can't start.
            services.AddDbContext<ApplicationDbContext>(options =>
                options.UseInMemoryDatabase(_dbName), optionsLifetime: ServiceLifetime.Singleton);
            services.AddDbContextFactory<ApplicationDbContext>(options =>
                options.UseInMemoryDatabase(_dbName));

            services.AddScoped<IAppDbContext>(sp =>
                sp.GetRequiredService<ApplicationDbContext>());

            services.AddSingleton(new Mock<IRssFeedReader>().Object);
            services.AddSingleton(new Mock<IContentScheduler>().Object);

            var sidecarMock = new Mock<ISidecarClient>();
            sidecarMock.Setup(x => x.SendPromptAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync("""{"score": 85, "feedback": "Good brand voice alignment"}""");
            services.AddSingleton(sidecarMock.Object);

            services.RemoveAll<IPlatformConnector>();
            var blogConnectorMock = new Mock<IPlatformConnector>();
            blogConnectorMock.Setup(x => x.PublishAsync(It.IsAny<PBA.Application.Common.Models.PlatformPublishRequest>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new PBA.Application.Common.Models.PlatformPublishResult(true, "https://blog.test/published-post", "published-post", null));
            services.AddKeyedSingleton<IPlatformConnector>(PBA.Domain.Enums.Platform.Blog, blogConnectorMock.Object);

            var transformerMock = new Mock<IContentTransformer>();
            transformerMock.Setup(x => x.TransformAsync(It.IsAny<PBA.Domain.Entities.Content>(), It.IsAny<PBA.Domain.Enums.Platform>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((PBA.Domain.Entities.Content c, PBA.Domain.Enums.Platform _, CancellationToken _) => c.Body);
            services.AddSingleton<IContentTransformer>(transformerMock.Object);

            OAuthServiceMock.Setup(x => x.GetAuthorizationUrlAsync(It.IsAny<PBA.Domain.Enums.Platform>(), It.IsAny<PBA.Domain.Enums.CredentialPurpose>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync("https://oauth.test/authorize?state=test");
            OAuthServiceMock.Setup(x => x.ExchangeCodeAsync(It.IsAny<PBA.Domain.Enums.Platform>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new PBA.Domain.Entities.PlatformCredential { Platform = PBA.Domain.Enums.Platform.LinkedIn, IsActive = true, EncryptedAccessToken = "encrypted" });
            services.AddSingleton(OAuthServiceMock.Object);
            services.RemoveAll<IYouTubeDisconnector>();
            services.AddSingleton(YouTubeDisconnectorMock.Object);

            var encryptorMock = new Mock<ITokenEncryptor>();
            encryptorMock.Setup(x => x.Encrypt(It.IsAny<string>())).Returns<string>(s => $"enc:{s}");
            encryptorMock.Setup(x => x.Decrypt(It.IsAny<string>())).Returns<string>(s => s.Replace("enc:", ""));
            services.AddSingleton(encryptorMock.Object);

            services.AddSingleton(RetryHandlerMock.Object);

            // Nothing in an integration test should reach a real bucket. Media hosting is stubbed
            // rather than left out: ContentPublisher takes it to release a staged clip after a held
            // post goes out, so an absent registration breaks every publish route.
            var mediaHostMock = new Mock<IMediaHost>();
            mediaHostMock.Setup(m => m.UploadAsync(
                    It.IsAny<byte[]>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new HostedMedia(
                    "https://media.test/staged.mp4", "staged.mp4"));
            services.RemoveAll<IMediaHost>();
            services.AddSingleton(mediaHostMock.Object);
        });

        builder.UseEnvironment("Testing");
    }
}
