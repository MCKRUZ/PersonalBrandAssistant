using PBA.Domain.Enums;

namespace PBA.Application.Common.Interfaces;

/// <summary>
/// What is being posted at this moment. A failed post stays marked failed for the whole of its retry, so
/// its record cannot say that another attempt is under way.
/// </summary>
public interface IPublishActivity
{
    /// <summary>
    /// Take this before reading the publish records. The other way round, an attempt that ends in between
    /// looks like an old failure that nobody is retrying.
    /// </summary>
    IReadOnlySet<(Guid ContentId, Platform Platform)> Posting();
}
