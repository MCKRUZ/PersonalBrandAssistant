using MediatR;
using Microsoft.EntityFrameworkCore;
using PBA.Application.Common.Interfaces;
using PBA.Application.Common.Models;
using PBA.Domain.Common;
using PBA.Domain.Enums;

namespace PBA.Application.Features.Content.Commands;

public static class RetryPlatformPublish
{
    public record Command(Guid ContentId, Platform Platform) : IRequest<Result<PublishRetryResult>>;

    internal sealed class Handler(
        IAppDbContext db,
        IPublishRetryHandler retryHandler) : IRequestHandler<Command, Result<PublishRetryResult>>
    {
        public async Task<Result<PublishRetryResult>> Handle(Command request, CancellationToken cancellationToken)
        {
            var failures = await db.ContentPlatformPublishes
                .Where(p =>
                    p.ContentId == request.ContentId
                    && p.Platform == request.Platform
                    && p.Status == PublishStatus.Failed)
                .ToListAsync(cancellationToken);

            // The attempt the page is showing, when a post has failed at more than one slot.
            var record = failures.MaxBy(p => p.PublishedAt);

            if (record is null)
                return Result<PublishRetryResult>.NotFound($"No failed publish found for {request.Platform}");

            return Result<PublishRetryResult>.Success(await retryHandler.RetryAsync(record.Id, cancellationToken));
        }
    }
}
