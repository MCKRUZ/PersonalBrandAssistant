namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Draws one channel for <see cref="SyntheticWorld.Generate"/>. Every non-view trait comes from
/// <c>traits</c> in a fixed order, and every view count from <c>views</c>, so the two never interact.
/// Each draw is made whether or not its result is used, which keeps later channels stable.
/// </summary>
internal static class SyntheticChannelGenerator
{
    public static SyntheticChannel Generate(SyntheticWorldSpec spec, int index, Random traits, Random views)
    {
        var ageDays = traits.Next(spec.AccountAgeDays.Min, spec.AccountAgeDays.Max + 1);
        var created = spec.Anchor.AddDays(-ageDays);
        var delayDays = traits.Next(0, Math.Min(ageDays, spec.MaxFirstUploadDelayDays) + 1);

        var hidden = traits.NextDouble() < spec.HiddenSubscriberFraction;
        var drawnSubscribers = LogUniform(traits, spec.Subscribers);

        var queries = DrawQueries(spec.Queries, spec.ExtraQueryProbability, traits);

        var vanishes = traits.NextDouble() < spec.VanishedFraction;
        var vanishOffset = traits.Next(1, spec.VanishWindowDays + 1) * (traits.Next(2) == 0 ? -1 : 1);

        var high = traits.NextDouble() < spec.HighUploadFraction;
        var drawnCount = traits.Next(spec.UploadCount.Min, spec.UploadCount.Max + 1);
        var count = high ? spec.HighUploadCount : drawnCount;

        var prefix = $"{SyntheticWorld.FixturePrefix}v{spec.Seed}_{index:D5}";
        var uploads = DrawUploads(spec, prefix, created.AddDays(delayDays), count, traits, views);

        return new SyntheticChannel(
            $"{SyntheticWorld.FixturePrefix}UC{spec.Seed}_{index:D5}",
            $"{SyntheticWorld.FixturePrefix}UU{spec.Seed}_{index:D5}",
            created,
            hidden ? null : drawnSubscribers,
            queries,
            vanishes ? spec.Anchor.AddDays(vanishOffset) : null,
            uploads);
    }

    private static IReadOnlyList<string> DrawQueries(IReadOnlyList<string> all, double extraProbability, Random traits)
    {
        var first = traits.Next(all.Count);
        var extra = traits.NextDouble() < extraProbability;
        var secondOffset = all.Count > 1 ? 1 + traits.Next(all.Count - 1) : 0;
        return extra && all.Count > 1
            ? [all[first], all[(first + secondOffset) % all.Count]]
            : [all[first]];
    }

    // Uploads start at the first upload and are spaced by drawn gaps. If they would run past the anchor
    // they are squeezed to fit, so no generated upload is scheduled in the future.
    private static IReadOnlyList<SyntheticVideo> DrawUploads(
        SyntheticWorldSpec spec, string prefix, DateTimeOffset firstUpload, int count, Random traits, Random views)
    {
        var gaps = new double[count];
        for (var n = 1; n < count; n++)
        {
            gaps[n] = spec.DaysBetweenUploads.Min
                + traits.NextDouble() * (spec.DaysBetweenUploads.Max - spec.DaysBetweenUploads.Min);
        }

        var total = gaps.Sum();
        var available = Math.Max(0, (spec.Anchor - firstUpload).TotalDays);
        var scale = total > available ? available / total : 1.0;

        var uploads = new SyntheticVideo[count];
        var offset = 0.0;
        for (var n = 0; n < count; n++)
        {
            offset += gaps[n] * scale;
            var publishedAt = firstUpload.AddDays(offset);
            uploads[n] = new SyntheticVideo($"{prefix}_{n:D4}",
                publishedAt > spec.Anchor ? spec.Anchor : publishedAt, LogUniform(views, spec.ViewsPerVideo));
        }

        return uploads;
    }

    private static long LogUniform(Random random, (long Min, long Max) range)
    {
        var low = Math.Log(Math.Max(1, range.Min));
        var high = Math.Log(Math.Max(1, range.Max));
        return (long)Math.Round(Math.Exp(low + random.NextDouble() * (high - low)));
    }
}
