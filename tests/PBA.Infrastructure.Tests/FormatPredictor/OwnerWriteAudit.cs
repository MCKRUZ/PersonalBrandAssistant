using Microsoft.EntityFrameworkCore;
using PBA.Domain.Entities.FormatPredictor;
using PBA.Domain.Enums;
using PBA.Infrastructure.Data;

namespace PBA.Infrastructure.Tests.FormatPredictor;

/// <summary>
/// Slice 8 plan, section 3, "Every write": reads every row of every table the model maps and checks its
/// <c>Source</c> against the channel it is about. A row is about a channel through CohortChannelId, CohortVideoId,
/// or a ChannelId or VideoId string. Tables come from the EF model, not a list, so a new table is checked unasked.
/// </summary>
internal static class OwnerWriteAudit
{
    internal sealed record Finding(string Table, string Problem);

    // StudyRowsByTable counts cohort-source rows not about an owner channel, for comparing with a run that has none.
    internal sealed record Report(IReadOnlyList<Finding> Findings, IReadOnlyDictionary<string, int> OwnerRowsByTable,
        int CohortHitsForOwner, IReadOnlyDictionary<string, int> StudyRowsByTable);

    public static Report Run(ApplicationDbContext db)
    {
        var channels = db.CohortChannels.AsNoTracking().ToList();
        var ownerById = channels.ToDictionary(c => c.Id, c => c.Source.IsOwner());
        var ownerByChannelId = channels.ToDictionary(c => c.ChannelId, c => c.Source.IsOwner(), StringComparer.Ordinal);
        var videos = db.CohortVideos.AsNoTracking().Select(v => new { v.Id, v.VideoId, v.CohortChannelId }).ToList();
        var ownerByVideo = videos.ToDictionary(v => v.Id, v => ownerById[v.CohortChannelId]);
        var ownerByVideoId = videos.ToDictionary(v => v.VideoId, v => ownerById[v.CohortChannelId], StringComparer.Ordinal);

        var findings = new List<Finding>();
        var ownerRows = new Dictionary<string, int>(StringComparer.Ordinal);
        var studyRows = new Dictionary<string, int>(StringComparer.Ordinal);
        var cohortHitsForOwner = 0;
        foreach (var type in db.Model.GetEntityTypes()
                     .Where(t => !t.IsOwned() && t.BaseType is null && t.FindPrimaryKey() is not null && !t.HasSharedClrType))
        {
            var clr = type.ClrType;
            var source = clr.GetProperty(nameof(CohortChannel.Source));
            if (source?.PropertyType != typeof(DataSource))
            {
                continue;
            }

            var links = new Func<object, bool?>[]
            {
                Link<Guid>(clr, nameof(CohortVideo.CohortChannelId), ownerById),
                Link<Guid>(clr, nameof(CohortVideoOutcome.CohortVideoId), ownerByVideo),
                Link<string>(clr, nameof(CohortChannel.ChannelId), ownerByChannelId),
                Link<string>(clr, nameof(CohortVideo.VideoId), ownerByVideoId),
            };
            foreach (var row in Load(db, clr))
            {
                var rowIsOwner = ((DataSource)source.GetValue(row)!).IsOwner();
                if (rowIsOwner)
                {
                    ownerRows[clr.Name] = ownerRows.GetValueOrDefault(clr.Name) + 1;
                }

                var about = links.Select(l => l(row)).FirstOrDefault(o => o is not null);
                if (!rowIsOwner && about != true)
                {
                    studyRows[clr.Name] = studyRows.GetValueOrDefault(clr.Name) + 1;
                }

                if (about is null || about == rowIsOwner)
                {
                    continue;
                }

                // Discovery records what a search returned under the cohort source, the owner's channel included.
                if (clr == typeof(DiscoveryHit) && about == true && !rowIsOwner)
                {
                    cohortHitsForOwner++;
                    continue;
                }

                findings.Add(new Finding(clr.Name, about == true ? "cohort-source row about an owner channel" : "owner-source row about a study channel"));
            }
        }

        return new Report(findings, ownerRows, cohortHitsForOwner, studyRows);
    }

    private static Func<object, bool?> Link<TKey>(Type clr, string name, IReadOnlyDictionary<TKey, bool> owner) where TKey : notnull
    {
        var property = clr.GetProperty(name);
        if (property is null || (Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType) != typeof(TKey))
        {
            return _ => null;
        }

        return row => property.GetValue(row) is TKey key && owner.TryGetValue(key, out var isOwner) ? isOwner : null;
    }

    private static List<object> Load(DbContext db, Type clr)
    {
        var set = typeof(DbContext).GetMethod(nameof(DbContext.Set), Type.EmptyTypes)!.MakeGenericMethod(clr).Invoke(db, null)!;
        return [.. ((IQueryable<object>)set).AsNoTracking()];
    }
}
