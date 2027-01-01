using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using PBA.Application.Common.Interfaces;
using PBA.Domain.Common;

namespace PBA.Application.Features.Ideas.Commands;

public static class RefreshIdeaSources
{
    public record Command : IRequest<Result<int>>;

    internal sealed class Handler(
        IAppDbContext db,
        IRssFeedReader feedReader,
        ILogger<Handler> logger) : IRequestHandler<Command, Result<int>>
    {
        public async Task<Result<int>> Handle(Command request, CancellationToken cancellationToken)
        {
            var sources = await db.IdeaSources
                .Where(s => s.IsEnabled && s.FeedUrl != null && s.FeedUrl != "")
                .ToListAsync(cancellationToken);

            var newIdeaCount = 0;

            foreach (var source in sources)
            {
                try
                {
                    var entries = await feedReader.ReadFeedAsync(
                        source.FeedUrl!, cancellationToken);

                    var stories = entries
                        .Select(e => new ReportedStory(e.Title, e.Description, e.Url, e.ThumbnailUrl,
                            e.Category ?? source.Category, e.PublishedAt))
                        .ToList();
                    var added = await StoryRecorder.RecordAsync(
                        db, StoryReporter.FromFeed(source), stories, DateTimeOffset.UtcNow, cancellationToken);
                    newIdeaCount += added.Count;

                    source.LastPolledAt = DateTimeOffset.UtcNow;
                    source.LastSuccessAt = DateTimeOffset.UtcNow;
                    source.ConsecutiveFailures = 0;
                    source.LastError = null;
                }
                catch (Exception ex)
                {
                    source.ConsecutiveFailures++;
                    source.LastError = ex.Message;
                    logger.LogWarning(ex, "Failed to refresh source {SourceName} ({SourceId})",
                        source.Name, source.Id);
                }
            }

            await db.SaveChangesAsync(cancellationToken);

            return Result<int>.Success(newIdeaCount);
        }
    }
}
