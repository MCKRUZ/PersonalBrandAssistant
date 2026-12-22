using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Retention;

/// <summary>
/// How one entity expires: its class, the name of its non-nullable DateTimeOffset clock property, and
/// whether it is kept indefinitely (FormatDefinition only).
/// </summary>
public sealed record RetentionRule(RetentionClass Class, string TimestampProperty, bool KeptIndefinitely = false);
