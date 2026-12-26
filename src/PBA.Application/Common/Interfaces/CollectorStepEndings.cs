namespace PBA.Application.Common.Interfaces;

/// <summary>
/// The two step endings that are not public-channel codes: a step that did its work, and a step that threw. Every
/// other stored ending is a <see cref="PublicChannelErrorCodes"/> stop code or a step's own stop (labelling's).
/// </summary>
public static class CollectorStepEndings
{
    public const string Finished = "Finished";
    public const string Error = "Error";
}
