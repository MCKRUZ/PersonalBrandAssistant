using MediatR;
using PBA.Api.Extensions;
using PBA.Application.Features.FormatPredictor.Queries;

namespace PBA.Api.Endpoints;

public static class FormatPredictorEndpoints
{
    public static void MapFormatPredictorEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/format-predictor").WithTags("FormatPredictor");
        group.MapGet("/status", async (ISender sender, CancellationToken ct) =>
            (await sender.Send(new GetFormatPredictorStatus.Query(), ct)).ToApiResult());
    }
}
