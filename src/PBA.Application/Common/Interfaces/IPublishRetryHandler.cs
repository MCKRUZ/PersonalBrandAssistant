using PBA.Application.Common.Models;

namespace PBA.Application.Common.Interfaces;

public interface IPublishRetryHandler
{
    Task<PublishRetryResult> RetryAsync(Guid publishRecordId, CancellationToken ct = default);
}
