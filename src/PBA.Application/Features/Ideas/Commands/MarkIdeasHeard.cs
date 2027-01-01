using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;

namespace PBA.Application.Features.Ideas.Commands;

/// <summary>Records that the reader has heard these stories, so no later brief repeats them. Being put in a
/// brief does not count as heard.</summary>
public static class MarkIdeasHeard
{
    public const int MaxIds = 200;

    public record Command(IReadOnlyList<Guid> IdeaIds) : IRequest<Result<Response>>;

    public record Response(int Heard, IReadOnlyList<Guid> NotFound);

    public sealed class Validator : AbstractValidator<Command>
    {
        public Validator()
        {
            RuleFor(x => x.IdeaIds).NotEmpty();
            RuleFor(x => x.IdeaIds).Must(ids => ids.Count <= MaxIds)
                .When(x => x.IdeaIds is not null)
                .WithMessage($"At most {MaxIds} ideas per call");
        }
    }

    public sealed class Handler(IAppDbContext db) : IRequestHandler<Command, Result<Response>>
    {
        public async Task<Result<Response>> Handle(Command request, CancellationToken cancellationToken)
        {
            var requestedIds = request.IdeaIds.Distinct().ToList();
            var requested = await db.Ideas
                .Where(i => requestedIds.Contains(i.Id))
                .Select(i => new { i.Id, StoryId = i.DuplicateOfId ?? i.Id })
                .ToListAsync(cancellationToken);

            // Hearing any copy is hearing the story, and the story is its primary idea.
            var storyIds = requested.Select(i => i.StoryId).Distinct().ToList();
            var stories = await db.Ideas.Where(i => storyIds.Contains(i.Id)).ToListAsync(cancellationToken);

            var now = DateTimeOffset.UtcNow;
            foreach (var story in stories) story.HeardAt ??= now;
            await db.SaveChangesAsync(cancellationToken);

            var notFound = requestedIds.Except(requested.Select(i => i.Id)).ToList();
            return Result<Response>.Success(new Response(stories.Count, notFound));
        }
    }
}
