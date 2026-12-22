using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using PBA.Infrastructure.Data;

namespace PBA.Infrastructure.Tests.FormatPredictor;

/// <summary>Every context it creates shares one InMemory store through an explicit root, so a guard's own
/// context and the test's asserting context are guaranteed to see the same rows.</summary>
internal sealed class InMemoryContextFactory : IDbContextFactory<ApplicationDbContext>
{
    private readonly DbContextOptions<ApplicationDbContext> _options;

    public InMemoryContextFactory(Action<DbContextOptionsBuilder<ApplicationDbContext>>? configure = null)
    {
        var builder = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseInMemoryDatabase($"fp-{Guid.NewGuid():N}", new InMemoryDatabaseRoot());
        configure?.Invoke(builder);
        _options = builder.Options;
    }

    public ApplicationDbContext CreateDbContext() => new(_options);

    /// <summary>A context over the same store with extra options, such as a throwing interceptor.</summary>
    public ApplicationDbContext CreateDbContext(Action<DbContextOptionsBuilder<ApplicationDbContext>> configure)
    {
        var builder = new DbContextOptionsBuilder<ApplicationDbContext>(_options);
        configure(builder);
        return new ApplicationDbContext(builder.Options);
    }
}
