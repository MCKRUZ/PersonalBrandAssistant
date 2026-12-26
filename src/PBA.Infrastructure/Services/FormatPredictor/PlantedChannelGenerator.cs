namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Generates one channel of a <see cref="PlantedOutcomeSpec"/> world. Traits come from the traits stream, views
/// from the views stream and video traits from the extras stream, as in <see cref="SyntheticChannelGenerator"/>;
/// the planted result and everything that follows from it come from a planted stream of their own.
/// </summary>
internal static class PlantedChannelGenerator
{
    // Successes must still be over the level after slow growth: a tau of 6 days leaves 90% by day 14.
    private const double SuccessFloor = 1.25;
    private const double SuccessCeiling = 20;
    private const double FailureCeiling = 0.85;

    public static (SyntheticChannel Channel, PlantedChannel Truth) Generate(SyntheticWorldSpec spec, int index,
        Random traits, Random views, Random extras, Random planted)
    {
        var p = spec.Planted!;
        var queryIndex = traits.Next(spec.Queries.Count);
        var discoveredAt = spec.Anchor.AddDays(-(0.5 + traits.NextDouble() * (p.DiscoveryLeadDays - 0.5)));
        var created = discoveredAt.AddDays(-(1 + traits.NextDouble() * 29));
        var hidden = traits.NextDouble() < spec.HiddenSubscriberFraction;
        var subscribers = SyntheticChannelGenerator.LogUniform(traits, spec.Subscribers);

        var missing = planted.NextDouble() < p.MissingFraction;
        var success = planted.NextDouble() < p.SuccessRates[queryIndex];
        var quitter = !missing && !success && planted.NextDouble() < p.QuitFraction;
        var vanishes = !missing && !success && !quitter && planted.NextDouble() < p.VanishFraction;
        var count = quitter ? planted.Next(0, 2) : planted.Next(p.WindowVideos.Min, p.WindowVideos.Max + 1);
        var times = Enumerable.Range(0, count)
            .Select(_ => spec.Anchor.AddDays(1 + planted.NextDouble() * (p.WindowSpanDays - 1)))
            .Order()
            .ToList();
        var vanishedAt = ClearOfReadings(spec.Anchor.AddDays(20 + planted.NextDouble() * 35), times);

        var prefix = $"{SyntheticWorld.FixturePrefix}v{spec.Seed}_{index:D5}";
        var range = success
            ? ((long)Math.Ceiling(p.Level * SuccessFloor), (long)(p.Level * SuccessCeiling))
            : (1L, (long)(p.Level * FailureCeiling));
        var uploads = new List<SyntheticVideo>(count + 1)
        {
            Video(spec, index, 0, prefix, discoveredAt, SyntheticChannelGenerator.LogUniform(views, spec.ViewsPerVideo), extras),
        };
        uploads.AddRange(times.Select((at, n) =>
            Video(spec, index, n + 1, prefix, at, SyntheticChannelGenerator.LogUniform(views, range), extras)));

        var channel = new SyntheticChannel(
            $"{SyntheticWorld.FixturePrefix}UC{spec.Seed}_{index:D5}",
            $"{SyntheticWorld.FixturePrefix}UU{spec.Seed}_{index:D5}",
            created,
            hidden ? null : subscribers,
            [spec.Queries[queryIndex]],
            vanishes ? vanishedAt : null,
            uploads);
        var truth = new PlantedChannel(channel.ChannelId, spec.Queries[queryIndex], success, quitter, missing, vanishes,
            [.. uploads.Skip(1).Select(v => v.VideoId)]);
        return (channel, truth);
    }

    // With one pass a day, a vanish between day 13 and day 17 of a video (day 14 plus the 2-day tolerance, a day
    // either side) can leave its reading unknowable: last seen before day 14, first missed after it. The rule then
    // calls it missing, not failed, so a planted failure keeps its vanish clear of those days for every video.
    private static DateTimeOffset ClearOfReadings(DateTimeOffset vanish, IReadOnlyList<DateTimeOffset> times)
    {
        foreach (var at in times)
        {
            if (vanish >= at.AddDays(13) && vanish <= at.AddDays(17))
            {
                vanish = at.AddDays(17.5);
            }
        }

        return vanish;
    }

    private static SyntheticVideo Video(SyntheticWorldSpec spec, int index, int n, string prefix, DateTimeOffset at,
        long views, Random extras) =>
        SyntheticChannelGenerator.WithExtraTraits(new SyntheticVideo($"{prefix}_{n:D4}", at, views), spec, index, n, extras);
}
