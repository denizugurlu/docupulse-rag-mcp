using DocuPulse.Api.Security;
using DocuPulse.Application.Contracts;
using DocuPulse.Application.Services;
using DocuPulse.Domain.Common;

namespace DocuPulse.Api.Endpoints;

public static class SearchEndpoints
{
    public static IEndpointRouteBuilder MapSearchEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/search", SearchAsync)
            .WithTags("Search")
            .RequireRateLimiting(RateLimitingExtensions.QueryPolicyName);

        return app;
    }

    private static async Task<IResult> SearchAsync(
        HybridSearchRequest request,
        HybridSearchService searchService,
        CancellationToken cancellationToken)
    {
        Result<HybridSearchResponse> result = await searchService.SearchAsync(request, cancellationToken);

        if (result.IsFailure)
        {
            int statusCode = result.Error.Type switch
            {
                ErrorType.Validation => StatusCodes.Status400BadRequest,
                ErrorType.NotFound => StatusCodes.Status404NotFound,
                _ => StatusCodes.Status500InternalServerError
            };

            return Results.Problem(
                title: result.Error.Code,
                detail: result.Error.Message,
                statusCode: statusCode);
        }

        return Results.Ok(result.Value);
    }
}