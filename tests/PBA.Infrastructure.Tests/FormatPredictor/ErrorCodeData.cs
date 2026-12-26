using Xunit;
using PBA.Application.Common.Interfaces;

namespace PBA.Infrastructure.Tests.FormatPredictor;

/// <summary>
/// Theory data drawn from the code table, so a code added later reaches every consumer's tests without
/// anyone listing it by hand.
/// </summary>
public static class ErrorCodeData
{
    /// <summary>Every code that ends a step's remaining calls.</summary>
    public static TheoryData<string> StepEndings() => [.. PublicChannelErrorCodes.All.Where(PublicChannelErrorCodes.EndsStep)];

    /// <summary>Every code a single call can fail with and the step goes on.</summary>
    public static TheoryData<string> ItemFailures() =>
        [.. PublicChannelErrorCodes.All.Where(c => PublicChannelErrorCodes.Classify(c)
            is PublicChannelErrorCategory.NotFound or PublicChannelErrorCategory.RetryThenSplit)];
}
