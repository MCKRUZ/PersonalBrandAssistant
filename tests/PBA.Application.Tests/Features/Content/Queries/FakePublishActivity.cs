using PBA.Application.Common.Interfaces;
using PBA.Domain.Enums;

namespace PBA.Application.Tests.Features.Content.Queries;

internal sealed class FakePublishActivity : IPublishActivity
{
    public HashSet<(Guid ContentId, Platform Platform)> InFlight { get; } = [];

    public IReadOnlySet<(Guid ContentId, Platform Platform)> Posting() => InFlight;
}
