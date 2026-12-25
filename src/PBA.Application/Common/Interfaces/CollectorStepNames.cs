namespace PBA.Application.Common.Interfaces;

/// <summary>
/// The collector steps' names, as each step reports itself and as the pass record and the ledger store them.
/// One list, so the status report reads the same names the steps write.
/// </summary>
public static class CollectorStepNames
{
    public const string Discovery = "Discovery";
    public const string Tracking = "Tracking";
    public const string ExistenceSweep = "ExistenceSweep";
    public const string Enrolment = "Enrolment";
    public const string Labelling = "Labelling";
    public const string Modelling = "Modelling";
}
