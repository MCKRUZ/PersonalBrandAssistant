using MediatR;
using PBA.Application.Common.Interfaces;
using PBA.Application.Common.Models;
using PBA.Domain.Common;
using PBA.Domain.Enums;

namespace PBA.Application.Features.Content.Commands;

public static class PublishContent
{
    public record Command(
        Guid ContentId,
        IReadOnlyList<Platform>? TargetPlatforms = null,
        MediaAttachment? Media = null) : IRequest<Result<PublishResult>>;

    internal sealed class Handler(
        IContentPublisher publisher) : IRequestHandler<Command, Result<PublishResult>>
    {
        public async Task<Result<PublishResult>> Handle(Command request, CancellationToken cancellationToken)
        {
            var result = await publisher.PublishAsync(
                request.ContentId, request.TargetPlatforms, request.Media, cancellationToken);

            // A call that names only other platforms reports the primary as not out, because it isn't.
            // That is no failure when one of the platforms it did name has the post.
            if (result.PrimarySuccess || result.SecondaryOutcomes.Any(o => o.Success))
                return result;

            return result.SecondaryOutcomes.Count == 0
                ? Result<PublishResult>.Fail("Primary platform publish failed")
                : Result<PublishResult>.Fail([.. result.SecondaryOutcomes.Select(o => $"{o.Platform}: {o.Error}")]);
        }
    }
}
