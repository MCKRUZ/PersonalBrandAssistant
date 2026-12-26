using Moq;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Application.Features.FormatPredictor.Owner;
using PBA.Application.Features.FormatPredictor.Queries;
using PBA.Domain.Common;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;
using PBA.Infrastructure.Services.FormatPredictor;
using static PBA.Application.Tests.FormatPredictor.GetFormatPredictorStatusHandlerTests;

namespace PBA.Application.Tests.FormatPredictor.Owner;

/// <summary>
/// An in-memory study seeded through <c>ResultsSeed</c>, a synthetic YouTube holding the owner's channels, and the
/// settings reader, so registration runs against the real odds code and the real fixture client.
/// </summary>
internal sealed class OwnerTestWorld : IDisposable
{
    public const string NewChannel = "FIXTURE_UCownernew";
    public const string PostedChannel = "FIXTURE_UCownerposted";

    private readonly Mock<IFormatPredictorSettingsReader> _reader = new();

    public OwnerTestWorld(FormatPredictorSettingsView? settings = null, FixtureSourceBehaviour? behaviour = null)
    {
        Settings = settings ?? GetFormatPredictorStatusHandlerTests.Settings();
        _reader.Setup(r => r.Read()).Returns(() => Settings);
        World = SyntheticWorld.FromChannels([
            new SyntheticChannel(NewChannel, "FIXTURE_UUownernew", Now.AddDays(-20), 0, ["owner"], null, []),
            new SyntheticChannel(PostedChannel, "FIXTURE_UUownerposted", Now.AddDays(-20), 0, ["owner"], null,
                [new SyntheticVideo("FIXTURE_vownerposted", Now.AddDays(-1), 100)]),
        ]);
        Client = new CountingSource(new FixturePublicChannelDataSource(World, new FixedClock(), behaviour));
    }

    public ApplicationDbContext Db { get; } = CreateContext();
    public FormatPredictorSettingsView Settings { get; set; }
    public SyntheticWorld World { get; }
    public CountingSource Client { get; }
    public IFormatPredictorSettingsReader Reader => _reader.Object;

    public Task<Result<OwnerChannelDto>> RegisterAsync(string channelId, Guid formatId,
        OwnerPlannedLength length = OwnerPlannedLength.Long) =>
        new RegisterOwnerChannel.Handler(Db, Reader, Client).Handle(new RegisterOwnerChannel.Command(channelId, formatId, length), default);

    public void Dispose() => Db.Dispose();

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>The fixture client, counting the calls registration makes.</summary>
    public sealed class CountingSource(IPublicChannelDataSource inner) : IPublicChannelDataSource
    {
        public int Calls { get; private set; }
        public DataSource Source => inner.Source;

        public Task<Result<SearchPage>> SearchVideosAsync(SearchRequest request, CancellationToken ct) => Count(inner.SearchVideosAsync(request, ct));
        public Task<Result<IReadOnlyList<ChannelFacts>>> GetChannelsAsync(IReadOnlyList<string> ids, CancellationToken ct) => Count(inner.GetChannelsAsync(ids, ct));
        public Task<Result<UploadsPage>> GetUploadsPageAsync(string id, string? token, CancellationToken ct) => Count(inner.GetUploadsPageAsync(id, token, ct));
        public Task<Result<IReadOnlyList<VideoStats>>> GetVideoStatsAsync(IReadOnlyList<string> ids, CancellationToken ct) => Count(inner.GetVideoStatsAsync(ids, ct));
        public Task<Result<IReadOnlyList<VideoDetails>>> GetVideoDetailsAsync(IReadOnlyList<string> ids, CancellationToken ct) => Count(inner.GetVideoDetailsAsync(ids, ct));

        private Task<T> Count<T>(Task<T> call)
        {
            Calls++;
            return call;
        }
    }
}
