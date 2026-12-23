using MediatR;
using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.FormatPredictor.Dtos;
using PBA.Domain.Common;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Labelling;

/// <summary>
/// Draws, or resumes, the owner's blind hand-check of the current labeller version on the active source. Eligible
/// videos have text, are not vanished, carry a labelled or exhausted label (the LLM's failures stay in) and no title
/// change since it. At most one video per channel, so one creator's look-alike titles can't narrow the range;
/// channels and each channel's videos are sorted by ID and then drawn with the stored seed, so a seed always gives
/// the same sample. On real data a decided version can't be redrawn, and a draw needs CheckSize eligible channels.
/// </summary>
public static class CreateLabelCheckSample
{
    /// <param name="Seed">For tests; the endpoint leaves it null and a random seed is stored.</param>
    public sealed record Command(int? Seed = null) : IRequest<Result<LabelCheckSampleDto>>;

    public sealed class Handler(IAppDbContext db, IFormatPredictorSettingsReader settingsReader)
        : IRequestHandler<Command, Result<LabelCheckSampleDto>>
    {
        public async Task<Result<LabelCheckSampleDto>> Handle(Command request, CancellationToken ct)
        {
            var s = settingsReader.Read();
            var (source, version) = ((DataSource)s.Source, s.Labelling.LabellerVersion);
            var open = await db.LabelCheckSamples.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Source == source && x.LabellerVersion == version && x.ClosedAt == null, ct);
            if (open is not null)
            {
                return await LabelCheckSamples.ToDtoAsync(db, open, ct);
            }

            var record = await db.LabellerVersionRecords.AsNoTracking()
                .SingleOrDefaultAsync(r => r.Source == source && r.LabellerVersion == version, ct);
            if (record is null)
            {
                return Result<LabelCheckSampleDto>.ValidationFailure([$"Labeller version {version} has not run on this source yet."]);
            }

            var live = source != DataSource.Fixture;
            if (live && record.CheckGate is LabelCheckGate.Passed or LabelCheckGate.Failed)
            {
                return Result<LabelCheckSampleDto>.Conflict(
                    $"Labeller version {version} was already checked ({record.CheckGate}). Fix the labels under a new version.");
            }

            var eligible = await LoadEligibleAsync(source, version, ct);
            var byChannel = eligible.GroupBy(e => e.ChannelId).OrderBy(g => g.Key).ToList();
            if (byChannel.Count == 0)
            {
                return Result<LabelCheckSampleDto>.ValidationFailure(["No labelled videos are eligible for a check."]);
            }

            if (live && byChannel.Count < s.Labelling.CheckSize)
            {
                return Result<LabelCheckSampleDto>.ValidationFailure([$"Only {byChannel.Count} channels are eligible; a check on "
                    + $"real data needs {s.Labelling.CheckSize}, one video each."]);
            }

            var sample = Draw(request.Seed ?? Random.Shared.Next(), version, source, s.Labelling.CheckSize, s.Now, eligible.Count, byChannel);
            db.LabelCheckSamples.Add(sample.Sample);
            db.LabelCheckItems.AddRange(sample.Items);
            await db.SaveChangesAsync(ct);
            return await LabelCheckSamples.ToDtoAsync(db, sample.Sample, ct);
        }

        private async Task<List<Eligible>> LoadEligibleAsync(DataSource source, string version, CancellationToken ct) =>
            await (from l in db.VideoLabels
                   join v in db.CohortVideos on l.CohortVideoId equals v.Id
                   where l.Source == source && l.LabellerVersion == version && (l.LabelledAt != null || l.ExhaustedAt != null)
                       && v.Status != VideoTrackingStatus.Vanished
                       && !db.CohortChannels.Any(c => c.Id == v.CohortChannelId && c.Status == CohortStatus.Vanished)
                       && db.CohortVideoText.Any(t => t.CohortVideoId == v.Id)
                       && (v.TitleChangedAt == null || v.TitleChangedAt <= (l.LabelledAt ?? l.ExhaustedAt))
                   select new Eligible(v.Id, v.CohortChannelId, l.LabelledAt == null, l.FormatDefinitionId, l.IsNoneOfThese, l.StoryType))
                .ToListAsync(ct);

        private static (LabelCheckSample Sample, List<LabelCheckItem> Items) Draw(int seed, string version, DataSource source,
            int checkSize, DateTimeOffset now, int eligibleVideos, List<IGrouping<Guid, Eligible>> byChannel)
        {
            var rng = new Random(seed);
            var channels = byChannel.ToArray();
            rng.Shuffle(channels);
            var picks = channels.Take(checkSize)
                .Select(g => g.OrderBy(e => e.VideoId).ElementAt(rng.Next(g.Count())))
                .ToList();
            var sample = new LabelCheckSample
            {
                CreatedAt = now, Seed = seed, LabellerVersion = version, RequestedSize = checkSize, DrawnSize = picks.Count,
                EligibleVideos = eligibleVideos, EligibleChannels = byChannel.Count, Source = source,
            };
            var items = picks.Select((e, i) => new LabelCheckItem
            {
                SampleId = sample.Id, Position = i + 1, CohortVideoId = e.VideoId, CreatedAt = now,
                LlmFailed = e.Failed, LlmFormatDefinitionId = e.Failed ? null : e.FormatId,
                LlmIsNoneOfThese = !e.Failed && e.IsNone, LlmStoryType = e.Failed ? null : e.StoryType, Source = source,
            }).ToList();
            return (sample, items);
        }

        private sealed record Eligible(Guid VideoId, Guid ChannelId, bool Failed, Guid? FormatId, bool IsNone, StoryType? StoryType);
    }
}
