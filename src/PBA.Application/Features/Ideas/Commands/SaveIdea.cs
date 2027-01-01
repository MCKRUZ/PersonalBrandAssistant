using MediatR;
using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;
using PBA.Domain.Entities;
using PBA.Domain.Enums;

namespace PBA.Application.Features.Ideas.Commands;

public static class SaveIdea
{
    public record Command : IRequest<Result>
    {
        public Guid IdeaId { get; init; }
        public string? Notes { get; init; }
        public IReadOnlyList<string> Tags { get; init; } = [];
    }

    internal sealed class Handler(IAppDbContext db) : IRequestHandler<Command, Result>
    {
        public async Task<Result> Handle(Command request, CancellationToken cancellationToken)
        {
            var storyId = await db.FindStoryIdAsync(request.IdeaId, cancellationToken);
            var idea = await db.Ideas
                .Include(i => i.SavedDetails)
                .FirstOrDefaultAsync(i => i.Id == storyId, cancellationToken);

            if (idea is null)
                return Result.NotFound($"Idea {request.IdeaId} not found");

            if (idea.SavedDetails is not null)
            {
                idea.SavedDetails.Notes = request.Notes;
                idea.SavedDetails.Tags = request.Tags.ToList();
            }
            else
            {
                db.SavedIdeas.Add(new SavedIdea
                {
                    IdeaId = idea.Id,
                    Notes = request.Notes,
                    Tags = request.Tags.ToList()
                });
            }

            idea.Status = IdeaStatus.Saved;
            await db.SaveChangesAsync(cancellationToken);

            return Result.Success();
        }
    }
}
