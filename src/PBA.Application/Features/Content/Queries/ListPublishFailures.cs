using MediatR;
using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Application.Features.Content.Dtos;
using PBA.Domain.Common;
using PBA.Domain.Enums;

namespace PBA.Application.Features.Content.Queries;

/// <summary>
/// Every post that failed on a platform and still has not gone out there. The content list cannot carry
/// this: it returns the most recently updated posts only, and a clip booked weeks ahead fails without
/// being updated.
/// </summary>
public static class ListPublishFailures
{
    public record Query : IRequest<Result<IReadOnlyList<PublishFailureDto>>>;

    internal sealed class Handler(IAppDbContext db, IPublishActivity activity)
        : IRequestHandler<Query, Result<IReadOnlyList<PublishFailureDto>>>
    {
        public async Task<Result<IReadOnlyList<PublishFailureDto>>> Handle(
            Query request, CancellationToken cancellationToken)
        {
            var posting = activity.Posting();
            var contents = await db.Contents
                .AsNoTracking()
                .Include(c => c.CrossPosts)
                .Where(c => c.Status != ContentStatus.Archived
                    && c.CrossPosts.Any(p => p.Status == PublishStatus.Failed))
                .ToListAsync(cancellationToken);

            var now = DateTimeOffset.UtcNow;
            var failures = contents
                .Where(c => c.MayBePosted())
                .SelectMany(c => PlatformPublishDto.CurrentPerPlatform(c.CrossPosts, posting)
                    .Where(p => p.PublishStatus == PublishStatus.Failed && !c.WillBeSentAgainAtItsSlot(p.Platform, now))
                    .Select(p => new PublishFailureDto
                    {
                        ContentId = c.Id,
                        Title = c.Title,
                        ContentType = c.ContentType,
                        ScheduledAt = c.ScheduledAt,
                        Publish = p
                    }))
                .OrderByDescending(f => f.Publish.PublishedAt)
                .ToList();

            return Result<IReadOnlyList<PublishFailureDto>>.Success(failures);
        }
    }
}
