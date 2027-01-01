using MediatR;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;

namespace PBA.Application.Features.Ideas.Commands;

public static class CreateIdea
{
    public record Command : IRequest<Result<Guid>>
    {
        public string Title { get; init; } = string.Empty;
        public string? Description { get; init; }
        public string? Url { get; init; }
        public string? Category { get; init; }
        public IReadOnlyList<string> Tags { get; init; } = [];

        /// <summary>Who is sending the story; "Manual" when left out.</summary>
        public string? SourceName { get; init; }

        /// <summary>When the story was published; now when left out.</summary>
        public DateTimeOffset? PublishedAt { get; init; }
    }

    internal sealed class Handler(IAppDbContext db) : IRequestHandler<Command, Result<Guid>>
    {
        public async Task<Result<Guid>> Handle(Command request, CancellationToken cancellationToken)
        {
            var now = DateTimeOffset.UtcNow;
            var story = new ReportedStory(
                request.Title, request.Description, request.Url, null, request.Category, request.PublishedAt ?? now)
            {
                Tags = request.Tags
            };

            var added = await StoryRecorder.RecordAsync(
                db, StoryReporter.FromSender(request.SourceName), [story], now, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);

            // A repeat is refused as a new idea, but the sighting just saved is kept.
            return added.Count == 0
                ? Result<Guid>.Conflict("An idea with the same URL or title already exists")
                : Result<Guid>.Success(added[0].Id);
        }
    }
}
