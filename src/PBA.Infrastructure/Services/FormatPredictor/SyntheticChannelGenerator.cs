namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// Draws one channel for <see cref="SyntheticWorld.Generate"/>. Slice 2's non-view traits come from
/// <c>traits</c> in a fixed order, every view count from <c>views</c>, and slice 3's per-video traits from
/// <c>extras</c>, so no stream ever shifts another. Each draw is made whether or not its result is used,
/// which keeps later channels stable.
/// </summary>
internal static class SyntheticChannelGenerator
{
    private static readonly string[] Categories = ["1", "10", "20", "22", "24", "27", "28"];

    public static SyntheticChannel Generate(SyntheticWorldSpec spec, int index, Random traits, Random views, Random extras)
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
        var uploads = DrawUploads(spec, index, prefix, created.AddDays(delayDays), count, traits, views, extras);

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

    // Uploads start at the first upload and are spaced by drawn gaps. If they would run past the anchor plus
    // the upload horizon they are squeezed to fit; with the default horizon of 0 none is in the future.
    private static IReadOnlyList<SyntheticVideo> DrawUploads(SyntheticWorldSpec spec, int index, string prefix,
        DateTimeOffset firstUpload, int count, Random traits, Random views, Random extras)
    {
        var gaps = new double[count];
        for (var n = 1; n < count; n++)
        {
            gaps[n] = spec.DaysBetweenUploads.Min
                + traits.NextDouble() * (spec.DaysBetweenUploads.Max - spec.DaysBetweenUploads.Min);
        }

        var limit = spec.Anchor.AddDays(spec.UploadHorizonDays);
        var total = gaps.Sum();
        var available = Math.Max(0, (limit - firstUpload).TotalDays);
        var scale = total > available ? available / total : 1.0;

        var uploads = new SyntheticVideo[count];
        var offset = 0.0;
        for (var n = 0; n < count; n++)
        {
            offset += gaps[n] * scale;
            var publishedAt = firstUpload.AddDays(offset);
            var video = new SyntheticVideo($"{prefix}_{n:D4}",
                publishedAt > limit ? limit : publishedAt, LogUniform(views, spec.ViewsPerVideo));
            uploads[n] = WithExtraTraits(video, spec, index, n, extras);
        }

        return uploads;
    }

    // Seven draws per video, always taken in this order, so a new option never moves a later video's traits.
    internal static SyntheticVideo WithExtraTraits(SyntheticVideo video, SyntheticWorldSpec spec, int index, int n, Random extras)
    {
        var isShort = extras.NextDouble() < spec.ShortFraction;
        var seconds = isShort ? extras.Next(15, 181) : extras.Next(181, 1801);
        var kids = extras.NextDouble() < spec.MadeForKidsFraction;
        var category = Categories[extras.Next(Categories.Length)];
        var tau = spec.GrowthTauDays.Min + extras.NextDouble() * (spec.GrowthTauDays.Max - spec.GrowthTauDays.Min);
        var vanishes = extras.NextDouble() < spec.VideoVanishedFraction;
        var offsetDays = (1 - extras.NextDouble()) * spec.VideoVanishWindowDays;

        return video with
        {
            DurationSeconds = seconds,
            MadeForKids = kids,
            CategoryId = category,
            GrowthTauDays = tau,
            Title = $"Synthetic video {n} of channel {index}",
            VanishedAt = vanishes ? video.PublishedAt.AddDays(offsetDays) : null,
        };
    }

    internal static long LogUniform(Random random, (long Min, long Max) range)
    {
        var low = Math.Log(Math.Max(1, range.Min));
        var high = Math.Log(Math.Max(1, range.Max));
        return (long)Math.Round(Math.Exp(low + random.NextDouble() * (high - low)));
    }
}
