using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;

namespace PBA.Application.Features.FormatPredictor.Labelling;

/// <summary>The formats the labeller offers today, in the order its prompt lists them. The labelling step and the
/// status report both render the prompt from this, so they can't disagree about whether it has drifted.</summary>
public static class ActiveLabelFormats
{
    public static async Task<IReadOnlyList<LabelFormat>> LoadAsync(IAppDbContext db, CancellationToken ct)
    {
        var formats = await db.FormatDefinitions.AsNoTracking().Where(f => f.IsActive)
            .Select(f => new LabelFormat(f.Id, f.Key, f.Name, f.Description, f.ExpectedLength))
            .ToListAsync(ct);
        return [.. formats.OrderBy(f => f.Key, StringComparer.Ordinal)];
    }
}
