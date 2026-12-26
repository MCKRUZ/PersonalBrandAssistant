using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Services.FormatPredictor;
using Xunit;

namespace PBA.Infrastructure.Tests.FormatPredictor;

// The formats are the study's sampling strata. The file must be a fair frame (plain formats included, no
// query shared between formats), and the seed must never overwrite what the owner changed in the database.
public partial class FormatDefinitionSeedTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    private readonly InMemoryContextFactory _factory = new();
    private readonly TestClock _clock = new(T0);

    private sealed class ListSource(IReadOnlyList<FormatDefinitionSeed> seeds) : IFormatDefinitionSource
    {
        public IReadOnlyList<FormatDefinitionSeed> Seeds { get; set; } = seeds;

        public IReadOnlyList<FormatDefinitionSeed> Load() => Seeds;
    }

    private static FormatDefinitionSeed Seed(string key, int ai = 3, params string[] queries) => new()
    {
        Key = key, Name = $"Name {key}", Description = $"Description {key}", ExpectedLength = FormatLength.Either,
        SearchQueries = queries.Length == 0 ? [$"query {key}"] : queries, AiFeasibility = ai, WorkPerVideo = 2,
    };

    private async Task<int> SeedAsync(IFormatDefinitionSource source)
    {
        await using var db = _factory.CreateDbContext();
        return await new FormatDefinitionSeedService(db, source, _clock).SeedAsync();
    }

    private List<FormatDefinition> Rows()
    {
        using var db = _factory.CreateDbContext();
        return db.FormatDefinitions.AsNoTracking().ToList();
    }

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex KebabKey();

    [Fact]
    public async Task SeedFile_AtLeast40Formats_AllRatingsProposed()
    {
        var seeds = new JsonFormatDefinitionSource().Load();

        Assert.True(seeds.Count >= 40, $"only {seeds.Count} formats");
        Assert.Equal(seeds.Count, seeds.Select(s => s.Key).Distinct(StringComparer.Ordinal).Count());
        Assert.All(seeds, s =>
        {
            Assert.InRange(s.SearchQueries.Count, 1, 3);
            Assert.InRange(s.AiFeasibility, 1, 5);
            Assert.InRange(s.WorkPerVideo, 1, 5);
        });

        Assert.Equal(seeds.Count, await SeedAsync(new ListSource(seeds)));
        var rows = Rows();
        Assert.Equal(seeds.Count, rows.Count);
        Assert.All(rows, r => Assert.Equal(RatingStatus.Proposed, r.RatingStatus));
    }

    [Fact]
    public void SeedFile_IncludesDullFormats()
    {
        var seeds = new JsonFormatDefinitionSource().Load();

        Assert.True(seeds.Count(s => s.DeliberatelyPlain) >= 5);
        Assert.True(seeds.Single(s => s.Key == "public-domain-photo-slideshow").DeliberatelyPlain);
        Assert.True(seeds.Single(s => s.Key == "silent-screen-recording").DeliberatelyPlain);
    }

    [Fact]
    public void SeedFile_FieldsWithinSchemaLimits()
    {
        var seeds = new JsonFormatDefinitionSource().Load();

        Assert.All(seeds, s =>
        {
            Assert.Matches(KebabKey(), s.Key);
            Assert.True(s.Key.Length <= 100, s.Key);
            Assert.False(string.IsNullOrWhiteSpace(s.Name));
            Assert.True(s.Name.Length <= 200, s.Key);
            Assert.False(string.IsNullOrWhiteSpace(s.Description));
            Assert.All(s.SearchQueries, q => Assert.True(!string.IsNullOrWhiteSpace(q) && q.Length <= 500, s.Key));
            Assert.Equal(s.SearchQueries.Count, s.SearchQueries.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        });
        var shared = seeds.SelectMany(s => s.SearchQueries.Select(q => (Query: q.ToLowerInvariant(), s.Key)))
            .GroupBy(x => x.Query).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.Empty(shared);
    }

    [Fact]
    public async Task Seed_AddsMissing_NeverOverwritesOwnerEdits()
    {
        var source = new ListSource([Seed("alpha"), Seed("beta"), Seed("gamma")]);
        Assert.Equal(3, await SeedAsync(source));
        await using (var owner = _factory.CreateDbContext())
        {
            var beta = await owner.FormatDefinitions.SingleAsync(f => f.Key == "beta");
            beta.AiFeasibility = 1;
            beta.WorkPerVideo = 5;
            beta.SearchQueries = ["owner query"];
            beta.RatingStatus = RatingStatus.ConfirmedByOwner;
            beta.IsActive = false;
            await owner.SaveChangesAsync();
        }

        source.Seeds = [Seed("alpha"), Seed("beta", ai: 4, "file query"), Seed("gamma"), Seed("delta")];
        _clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(1, await SeedAsync(source));

        var rows = Rows().ToDictionary(r => r.Key);
        var edited = rows["beta"];
        Assert.Equal((1, 5), (edited.AiFeasibility, edited.WorkPerVideo));
        Assert.Equal(["owner query"], edited.SearchQueries);
        Assert.Equal(RatingStatus.ConfirmedByOwner, edited.RatingStatus);
        Assert.False(edited.IsActive);
        var added = rows["delta"];
        Assert.Equal(RatingStatus.Proposed, added.RatingStatus);
        Assert.True(added.IsActive);
        Assert.Equal(T0.AddDays(1), added.CreatedAt);
        Assert.Equal(T0, rows["alpha"].CreatedAt);
        Assert.Equal(T0, rows["gamma"].CreatedAt);
    }

    [Fact]
    public async Task Seed_NothingMissing_ReturnsZeroAndWritesNothing()
    {
        var source = new ListSource([Seed("alpha"), Seed("beta")]);
        await SeedAsync(source);
        var before = Rows().Select(r => r.Id).ToHashSet();

        Assert.Equal(0, await SeedAsync(source));

        Assert.Equal(before, Rows().Select(r => r.Id).ToHashSet());
    }

    [Fact]
    public async Task Seed_KeyRemovedFromFile_RowKept()
    {
        await SeedAsync(new ListSource([Seed("alpha"), Seed("beta")]));
        var beta = Rows().Single(r => r.Key == "beta");

        await SeedAsync(new ListSource([Seed("alpha")]));

        var kept = Rows().Single(r => r.Key == "beta");
        Assert.Equal((beta.Id, beta.Name, beta.IsActive), (kept.Id, kept.Name, kept.IsActive));
    }

    // "none" is the labeller's answer for "no format fits"; a format with that key would make the answer ambiguous.
    [Theory]
    [InlineData("none")]
    [InlineData("None")]
    public async Task Seed_KeyNone_IsRefusedAndNothingIsWritten(string key)
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => SeedAsync(new ListSource([Seed("alpha"), Seed(key)])));

        Assert.Empty(Rows());
    }
}
