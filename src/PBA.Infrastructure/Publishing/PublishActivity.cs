using PBA.Application.Common.Interfaces;
using PBA.Domain.Enums;

namespace PBA.Infrastructure.Publishing;

public sealed class PublishActivity : IPublishActivity
{
    public IReadOnlySet<(Guid ContentId, Platform Platform)> Posting() => PublishGate.Posting();
}
