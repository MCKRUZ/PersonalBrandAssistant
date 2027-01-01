using Microsoft.Extensions.DependencyInjection;
using PBA.Infrastructure.Services.Radar;
using Xunit;

namespace PBA.Api.Tests;

// The merge sweep and the daily brief both look this up at run time, where a missing registration only shows as a log line.
public class StoryMergerRegistrationTests(TestWebApplicationFactory factory) : IClassFixture<TestWebApplicationFactory>
{
    [Fact]
    public async Task StoryMerger_ResolvesFromTheAppsOwnContainer_AndRuns()
    {
        using var scope = factory.Services.CreateScope();

        await scope.ServiceProvider.GetRequiredService<StoryMerger>().MergePendingAsync(CancellationToken.None);
    }
}
