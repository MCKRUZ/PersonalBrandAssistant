using PBA.Domain.Enums;

namespace PBA.Infrastructure.Services.FormatPredictor;

/// <summary>One active format as the prompt lists it.</summary>
public sealed record LabelFormat(Guid Id, string Key, string Name, string Description, FormatLength ExpectedLength);
