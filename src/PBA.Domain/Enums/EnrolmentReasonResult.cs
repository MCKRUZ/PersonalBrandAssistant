namespace PBA.Domain.Enums;

/// <summary>One enrolment rule and its result, stored as jsonb inside an enrolment decision.</summary>
public sealed record EnrolmentReasonResult(EnrolmentRule Rule, RuleResult Result);
