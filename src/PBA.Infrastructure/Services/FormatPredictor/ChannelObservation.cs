namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>What a channels.list answer said about one enrolled channel. A failed call is never an observation.</summary>
public enum ChannelObservation
{
    Returned = 0,
    Omitted = 1
}
