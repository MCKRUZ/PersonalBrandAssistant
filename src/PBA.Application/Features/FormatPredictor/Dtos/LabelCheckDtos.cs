using PBA.Domain.Enums;

namespace PBA.Application.Features.FormatPredictor.Dtos;

public sealed record LabelCheckSampleDto(Guid Id, string LabellerVersion, DataSource Source, DateTimeOffset CreatedAt,
    DateTimeOffset? ClosedAt, int RequestedSize, int DrawnSize, int EligibleVideos, int EligibleChannels, int Answered,
    LabelCheckGate? Gate);

public sealed record LabelCheckFormatOptionDto(string Key, string Name, string Description);

public sealed record LabelCheckStoryTypeOptionDto(StoryType Type, string Name, string Meaning);

/// <summary>One item as the owner sees it. Blind by construction: there is no field for the LLM's answer, which a
/// reflection test pins, so the owner can't anchor on it.</summary>
public sealed record LabelCheckItemDto(int Position, string? Title, int? DurationSeconds, bool? LikelyShort,
    bool? MadeForKids, string? CategoryId, DateTimeOffset? TitleKeptUntil, bool Answerable,
    LabelCheckDropReason? DropReason, string? OwnerFormatKey, StoryType? OwnerStoryType, DateTimeOffset? AnsweredAt);

public sealed record LabelCheckItemsDto(Guid SampleId, string LabellerVersion, DataSource Source, bool IsFixture,
    bool IsClosed, int Size, int Answered, int StillToAnswer, IReadOnlyList<LabelCheckFormatOptionDto> Formats,
    IReadOnlyList<LabelCheckStoryTypeOptionDto> StoryTypes, string PrecedenceRule, IReadOnlyList<LabelCheckItemDto> Items);

/// <summary>A field's agreement with its 90% Wilson range and the n it rests on.</summary>
public sealed record AgreementDto(int Agreements, int Answered, double Rate, double Low, double High);

public sealed record LabelCheckDisagreementDto(int Position, string? Title, string LlmFormatKey, StoryType? LlmStoryType,
    bool LlmFailed, string OwnerFormatKey, StoryType? OwnerStoryType, bool FormatAgrees, bool StoryAgrees);

/// <summary>While the sample is open only Size and Answered are filled: no rate, gate or disagreement is revealed.</summary>
public sealed record LabelCheckResultDto(Guid SampleId, bool IsClosed, bool IsFixture, int Size, int Answered,
    AgreementDto? Format, AgreementDto? Story, int? BothAgreements, int? Excluded,
    IReadOnlyDictionary<string, int> DroppedByReason, LabelCheckGate? Gate,
    IReadOnlyList<LabelCheckDisagreementDto> Disagreements, string RangeNote);
