using MediatR;
using PBA.Api.Extensions;
using PBA.Application.Features.ChannelAnalytics.Queries;
using PBA.Application.Features.FormatPredictor.Labelling;
using PBA.Application.Features.FormatPredictor.Models;
using PBA.Application.Features.FormatPredictor.Owner;
using PBA.Application.Features.FormatPredictor.Queries;
using PBA.Application.Features.FormatPredictor.Results;
using PBA.Domain.Enums;

namespace PBA.Api.Endpoints;

public static class FormatPredictorEndpoints
{
    public static void MapFormatPredictorEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/format-predictor").WithTags("FormatPredictor");
        group.MapGet("/status", async (ISender sender, CancellationToken ct) =>
            (await sender.Send(new GetFormatPredictorStatus.Query(), ct)).ToApiResult());
        // Our own estimates, computed on request. Level defaults to the headline level, epoch to the one with the
        // most resolved channels; an unknown level or epoch is a 400.
        group.MapGet("/results", async (long? level, DateOnly? epoch, ISender sender, CancellationToken ct) =>
            (await sender.Send(new GetFormatPredictorResults.Query(level, epoch), ct)).ToApiResult());
        group.MapGet("/models", async (ISender sender, CancellationToken ct) =>
            (await sender.Send(new GetFormatPredictorModels.Query(), ct)).ToApiResult());
        // Live calls on the owner's Analytics connection; a good answer is kept in memory for 10 minutes, nothing is stored
        // (slice 8 plan, section 6).
        group.MapGet("/short-guess-check", async (ISender sender, CancellationToken ct) =>
            (await sender.Send(new GetShortGuessCheck.Query(), ct)).ToApiResult());
        MapLabelCheck(group.MapGroup("/label-check"));
        MapOwnerChannels(group.MapGroup("/owner-channels"));
    }

    /// <summary>The owner's own channels against the predictions (slice 8). Registration locks the predictions; there is
    /// no edit or delete: a note is the only thing that can be added later.</summary>
    private static void MapOwnerChannels(RouteGroupBuilder owner)
    {
        owner.MapGet("", async (ISender sender, CancellationToken ct) =>
            (await sender.Send(new GetOwnerChannels.Query(), ct)).ToApiResult());
        owner.MapPost("", async (OwnerChannelBody body, ISender sender, CancellationToken ct) =>
            (await sender.Send(new RegisterOwnerChannel.Command(body.ChannelId, body.FormatId, body.PlannedLength), ct)).ToApiResult());
        owner.MapPost("/{id:guid}/notes", async (Guid id, OwnerNoteBody body, ISender sender, CancellationToken ct) =>
            (await sender.Send(new AddOwnerChannelNote.Command(id, body.Text), ct)).ToApiResult());
    }

    /// <summary>The owner's blind hand-check of the labels. Starting resumes an open check; items never carry the
    /// LLM's answer, and the result shows only progress until the check is closed.</summary>
    private static void MapLabelCheck(RouteGroupBuilder check)
    {
        check.MapGet("", async (ISender sender, CancellationToken ct) =>
            (await sender.Send(new ListLabelCheckSamples.Query(), ct)).ToApiResult());
        check.MapPost("", async (ISender sender, CancellationToken ct) =>
            (await sender.Send(new CreateLabelCheckSample.Command(), ct)).ToApiResult());
        check.MapGet("/{id:guid}/items", async (Guid id, ISender sender, CancellationToken ct) =>
            (await sender.Send(new GetLabelCheckItems.Query(id), ct)).ToApiResult());
        check.MapPut("/{id:guid}/items/{position:int}", async (Guid id, int position, LabelCheckAnswerBody body,
                ISender sender, CancellationToken ct) =>
            (await sender.Send(new AnswerLabelCheckItem.Command(id, position, body.FormatKey, body.StoryType), ct)).ToApiResult());
        check.MapPost("/{id:guid}/close", async (Guid id, ISender sender, CancellationToken ct) =>
            (await sender.Send(new CloseLabelCheckSample.Command(id), ct)).ToApiResult());
        check.MapGet("/{id:guid}/result", async (Guid id, ISender sender, CancellationToken ct) =>
            (await sender.Send(new GetLabelCheckResult.Query(id), ct)).ToApiResult());
    }
}

public sealed record LabelCheckAnswerBody(string FormatKey, StoryType StoryType);

public sealed record OwnerChannelBody(string ChannelId, Guid FormatId, OwnerPlannedLength PlannedLength);

public sealed record OwnerNoteBody(string Text);
