using MediatR;
using PBA.Api.Extensions;
using PBA.Application.Features.FormatPredictor.Labelling;
using PBA.Application.Features.FormatPredictor.Models;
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
        MapLabelCheck(group.MapGroup("/label-check"));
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
