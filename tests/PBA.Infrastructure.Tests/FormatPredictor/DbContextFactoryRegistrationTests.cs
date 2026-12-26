using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PBA.Application.Common.Interfaces;
using PBA.Infrastructure.Data;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The quota guard is a singleton that writes its ledger through its own context from a factory.
// A singleton factory that depends on scoped DbContextOptions fails under scope validation (on by
// default in Development), so this proves both registrations resolve side by side. Nothing connects.
public class DbContextFactoryRegistrationTests
{
    [Fact]
    public void AddInfrastructureDependencies_FactoryAndScopedContext_BothResolveUnderScopeValidation()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Database=pba_unit_test"
            })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructureDependencies(configuration);
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });

        var factory = provider.GetRequiredService<IDbContextFactory<ApplicationDbContext>>();
        using var fromFactory = factory.CreateDbContext();
        using var scope = provider.CreateScope();
        var scoped = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var viaInterface = scope.ServiceProvider.GetRequiredService<IAppDbContext>();

        Assert.NotSame(fromFactory, scoped);
        Assert.Same(scoped, viaInterface);
        Assert.True(fromFactory.Database.IsNpgsql());
        Assert.True(scoped.Database.IsNpgsql());
    }
}
