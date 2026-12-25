using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PBA.Application.Common.Interfaces;
using PBA.Infrastructure;
using PBA.Infrastructure.Security;
using Xunit;

namespace PBA.Infrastructure.Tests.Security;

public class YouTubeDisconnectorRegistrationTests
{
    private static ServiceCollection RealServices()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Database=pba_test",
                // A throwaway all-zero key: the test never encrypts anything real.
                ["Encryption:Key"] = Convert.ToBase64String(new byte[32])
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddInfrastructureDependencies(configuration);

        return services;
    }

    // The endpoint tests use a mock disconnector, so this proves the real one is wired to the
    // YouTube provider (the thing that talks to Google) rather than failing at request time.
    [Fact]
    public void AddInfrastructureDependencies_ResolvesTheYouTubeDisconnector()
    {
        using var provider = RealServices().BuildServiceProvider();
        using var scope = provider.CreateScope();

        Assert.IsType<YouTubeDisconnector>(scope.ServiceProvider.GetRequiredService<IYouTubeDisconnector>());
    }

    // The 30-day deletion only happens if the monitor is registered and can build its check.
    [Fact]
    public void AddInfrastructureDependencies_RegistersTheYouTubeConsentMonitorAndItsCheck()
    {
        var services = RealServices();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        Assert.Contains(services, d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(YouTubeConsentMonitor));
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<YouTubeConsentCheck>());
    }
}
