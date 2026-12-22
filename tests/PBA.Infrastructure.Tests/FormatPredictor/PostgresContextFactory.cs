using Microsoft.EntityFrameworkCore;
using PBA.Infrastructure.Data;

namespace PBA.Infrastructure.Tests.FormatPredictor;

/// <summary>A context factory over a Postgres test database, for a <see cref="CollectorPassHarness"/> on Postgres.</summary>
internal sealed class PostgresContextFactory(DbContextOptions<ApplicationDbContext> options) : IDbContextFactory<ApplicationDbContext>
{
    public ApplicationDbContext CreateDbContext() => new(options);
}
