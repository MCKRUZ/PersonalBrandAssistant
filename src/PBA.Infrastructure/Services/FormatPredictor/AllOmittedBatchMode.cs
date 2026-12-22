namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>
/// How the fixture answers a video batch in which every id is omitted. Both mean "every requested id was
/// omitted"; which one the live API uses is Unverified until slice 6.
/// </summary>
public enum AllOmittedBatchMode
{
    EmptyList = 0,
    NotFound = 1,
}
