namespace PBA.Domain.Enums;

/// <summary>Why a freeze's test enrolment closed (slice 7 plan 5.3). Stored as int: never renumber.</summary>
public enum TestCloseReason
{
    SlotsFull = 0,
    CloseByReached = 1
}
