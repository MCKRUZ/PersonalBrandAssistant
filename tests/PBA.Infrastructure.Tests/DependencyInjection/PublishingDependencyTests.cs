using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using PBA.Application.Common.Interfaces;
using PBA.Application.Common.Models;
using PBA.Domain.Entities;
using PBA.Domain.Enums;
using PBA.Infrastructure.Connectors;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Publishing;
using PBA.Infrastructure.Security;
using PBA.Infrastructure.Transformers;
using Xunit;

namespace PBA.Infrastructure.Tests.DependencyInjection;

public class PublishingDependencyTests : IDisposable
{
    private readonly ServiceProvider _provider;

    public PublishingDependencyTests()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Encryption:Key"] = Convert.ToBase64String(new byte[32]),
                ["Publishing:Medium:Enabled"] = "true",
                ["Publishing:Substack:Enabled"] = "true",
                ["Publishing:Substack:PublicationSlug"] = "test",
                ["Publishing:LinkedIn:ClientId"] = "test",
                ["Publishing:LinkedIn:ClientSecret"] = "test",
                ["Publishing:LinkedIn:RedirectUri"] = "https://localhost/callback",
                ["Publishing:Twitter:ClientId"] = "test",
                ["Publishing:Twitter:ClientSecret"] = "test",
                ["Publishing:Twitter:RedirectUri"] = "https://localhost/callback",
                ["BlogConnector:RepoPath"] = "/tmp",
                ["BlogConnector:TemplatePath"] = "/tmp/template.html",
                ["ContentTransformer:BaseUrl"] = "https://test.example.com",
            })
            .Build();

        var services = new ServiceCollection();

        services.AddDbContext<ApplicationDbContext>(o =>
            o.UseInMemoryDatabase($"PublishingDI_{Guid.NewGuid()}"));
        services.AddScoped<IAppDbContext>(sp =>
            sp.GetRequiredService<ApplicationDbContext>());

        services.AddSingleton(Mock.Of<IProcessRunner>());
        services.AddSingleton(Mock.Of<ISidecarClient>());
        services.AddSingleton(Mock.Of<IBackgroundJobClient>());
        services.AddLogging();
        services.AddHttpClient();

        services.Configure<BlogConnectorOptions>(config.GetSection(BlogConnectorOptions.SectionName));
        services.AddScoped<IContentPublisher, ContentPublisher>();

        services.AddPublishingDependencies(config);

        _provider = services.BuildServiceProvider();
    }

    [Theory]
    [InlineData(Platform.Blog, typeof(BlogConnector))]
    [InlineData(Platform.Medium, typeof(MediumConnector))]
    [InlineData(Platform.LinkedIn, typeof(LinkedInConnector))]
    [InlineData(Platform.Twitter, typeof(TwitterConnector))]
    [InlineData(Platform.Substack, typeof(SubstackConnector))]
    public void ResolveKeyedConnector_ReturnsCorrectType(Platform platform, Type expectedType)
    {
        using var scope = _provider.CreateScope();
        var connector = scope.ServiceProvider.GetKeyedService<IPlatformConnector>(platform);

        Assert.NotNull(connector);
        Assert.IsType(expectedType, connector);
    }

    [Theory]
    [InlineData(Platform.Blog, typeof(BlogFormatter))]
    [InlineData(Platform.Medium, typeof(MediumFormatter))]
    [InlineData(Platform.LinkedIn, typeof(LinkedInFormatter))]
    [InlineData(Platform.Twitter, typeof(TwitterFormatter))]
    [InlineData(Platform.Substack, typeof(SubstackFormatter))]
    public void ResolveKeyedFormatter_ReturnsCorrectType(Platform platform, Type expectedType)
    {
        using var scope = _provider.CreateScope();
        var formatter = scope.ServiceProvider.GetKeyedService<IPlatformFormatter>(platform);

        Assert.NotNull(formatter);
        Assert.IsType(expectedType, formatter);
    }

    [Fact]
    public void ResolveContentTransformer_ReturnsContentTransformer()
    {
        using var scope = _provider.CreateScope();
        var transformer = scope.ServiceProvider.GetRequiredService<IContentTransformer>();

        Assert.IsType<ContentTransformer>(transformer);
    }

    [Fact]
    public void ResolveTokenEncryptor_ReturnsSingleton()
    {
        using var scope1 = _provider.CreateScope();
        using var scope2 = _provider.CreateScope();
        var first = scope1.ServiceProvider.GetRequiredService<ITokenEncryptor>();
        var second = scope2.ServiceProvider.GetRequiredService<ITokenEncryptor>();

        Assert.Same(first, second);
        Assert.IsType<TokenEncryptor>(first);
    }

    [Fact]
    public void ResolveOAuthService_ReturnsScoped()
    {
        using var scope1 = _provider.CreateScope();
        using var scope2 = _provider.CreateScope();
        var first = scope1.ServiceProvider.GetRequiredService<IOAuthService>();
        var second = scope2.ServiceProvider.GetRequiredService<IOAuthService>();

        Assert.IsType<OAuthService>(first);
        Assert.NotSame(first, second);
    }

    [Fact]
    public void ResolvePublishRetryHandler_ReturnsHandler()
    {
        using var scope = _provider.CreateScope();
        var handler = scope.ServiceProvider.GetRequiredService<IPublishRetryHandler>();

        Assert.IsType<PublishRetryHandler>(handler);
    }

    [Fact]
    public void ResolveContentPublisher_ReturnsPublisher()
    {
        using var scope = _provider.CreateScope();
        var publisher = scope.ServiceProvider.GetRequiredService<IContentPublisher>();

        Assert.IsType<ContentPublisher>(publisher);
    }

    [Theory]
    [InlineData(nameof(MediumConnector), "https://api.medium.com")]
    [InlineData(nameof(LinkedInConnector), "https://api.linkedin.com")]
    [InlineData(nameof(TwitterConnector), "https://api.x.com")]
    [InlineData(nameof(SubstackConnector), "https://test.substack.com")]
    public void HttpClientFactory_ConfiguresBaseAddress(string clientName, string expectedBase)
    {
        var factory = _provider.GetRequiredService<IHttpClientFactory>();
        var client = factory.CreateClient(clientName);

        Assert.NotNull(client.BaseAddress);
        Assert.StartsWith(expectedBase, client.BaseAddress!.ToString());
    }

    // The named client being configured is not enough: a connector registered as a plain keyed type
    // is built straight from the container and handed a bare HttpClient, so every relative request
    // throws "An invalid request URI was provided" (LinkedIn, 2026-11-24). Check the client the
    // keyed connector actually holds, for every connector whose typed client sets a BaseAddress.
    [Theory]
    [InlineData(Platform.Medium, "https://api.medium.com")]
    [InlineData(Platform.LinkedIn, "https://api.linkedin.com")]
    [InlineData(Platform.Twitter, "https://api.x.com")]
    [InlineData(Platform.Substack, "https://test.substack.com")]
    [InlineData(Platform.TikTok, "https://api.buffer.com")]
    public void ResolveKeyedConnector_HoldsTheConfiguredHttpClient(Platform platform, string expectedBase)
    {
        using var scope = _provider.CreateScope();
        var connector = scope.ServiceProvider.GetRequiredKeyedService<IPlatformConnector>(platform);

        var field = connector.GetType()
            .GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .Single(f => f.FieldType == typeof(HttpClient));
        var client = (HttpClient)field.GetValue(connector)!;

        Assert.NotNull(client.BaseAddress);
        Assert.StartsWith(expectedBase, client.BaseAddress!.ToString());
    }

    // A platform that only takes text used to publish a clip's caption and report success. Covers every
    // registered connector, so a new text-only one cannot bring that back.
    [Fact]
    public async Task PublishAsync_ClipToAPlatformWithoutVideo_IsRefused()
    {
        using var scope = _provider.CreateScope();
        var clip = new PlatformPublishRequest(
            new Content { Title = "", Body = "Caption.", ContentType = ContentType.SocialClip },
            "Caption.", [], null, PublishMode.Publish, null,
            Media: new MediaAttachment(new byte[8], "clip.mp4", "video/mp4"));

        var textOnly = Enum.GetValues<Platform>()
            .Select(p => scope.ServiceProvider.GetKeyedService<IPlatformConnector>(p))
            .OfType<IPlatformConnector>()
            .Where(c => !c.GetCapabilities().SupportedMediaTypes.Any(t => t.StartsWith("video/")))
            .ToList();

        Assert.Contains(textOnly, c => c.Platform == Platform.Twitter);
        foreach (var connector in textOnly)
        {
            var result = await connector.PublishAsync(clip, CancellationToken.None);

            Assert.False(result.Success);
            Assert.Equal($"Posting video to {connector.Platform} is not supported, so nothing was posted.",
                result.ErrorMessage);
        }
    }

    public void Dispose()
    {
        _provider.Dispose();
    }
}
