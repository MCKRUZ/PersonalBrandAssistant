using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Entities;

namespace PBA.Application.Features.Ideas;

/// <summary>Finds the story behind an idea: its primary when it is a copy, otherwise the idea itself. Copies are
/// hidden and the brief looks only at primaries, so what the reader does to a copy belongs on the story.</summary>
internal static class StoryLookup
{
    /// <summary>An unknown idea gives an id that matches nothing.</summary>
    public static Task<Guid> FindStoryIdAsync(this IAppDbContext db, Guid ideaId, CancellationToken ct) =>
        db.Ideas.Where(i => i.Id == ideaId).Select(i => i.DuplicateOfId ?? i.Id).FirstOrDefaultAsync(ct);

    public static async Task<Idea> FindStoryAsync(this IAppDbContext db, Idea idea, CancellationToken ct) =>
        idea.DuplicateOfId is { } storyId ? await db.Ideas.SingleAsync(i => i.Id == storyId, ct) : idea;
}
