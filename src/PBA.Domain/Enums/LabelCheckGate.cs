namespace PBA.Domain.Enums;

/// <summary>
/// The result of a closed hand-check sample, judged in this order: a fixture sample proves nothing about real
/// labels; too few answers can't pass; otherwise both fields must reach the threshold. Stored as int; values are
/// pinned by <c>StoredEnumValuesTests</c>.
/// </summary>
public enum LabelCheckGate
{
    NotOnRealData = 0,
    InsufficientAnswers = 1,
    Passed = 2,
    Failed = 3
}
