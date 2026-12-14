using DocuPulse.Api.Security;
using DocuPulse.Application.Contracts;
using DocuPulse.Application.Services;
using DocuPulse.Domain.Common;
using DocuPulse.Domain.Entities;
using Microsoft.AspNetCore.Mvc;

namespace DocuPulse.Api.Endpoints;

public static class DocumentEndpoints
{
    public static IEndpointRouteBuilder MapDocumentEndpoints(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/documents").WithTags("Documents");

        // Yazma ve silme uçları: opsiyonel X-Api-Key + Write Sliding Window Rate Limit
        group.MapPost("/", UploadDocumentAsync)
            .DisableAntiforgery()
            .AddEndpointFilter<ApiKeyEndpointFilter>()
            .RequireRateLimiting(RateLimitingExtensions.WritePolicyName);

        group.MapDelete("/{id:guid}", DeleteDocumentAsync)
            .AddEndpointFilter<ApiKeyEndpointFilter>()
            .RequireRateLimiting(RateLimitingExtensions.WritePolicyName);

        // Okuma uçları: Query Sliding Window Rate Limit
        group.MapGet("/", ListDocumentsAsync)
            .RequireRateLimiting(RateLimitingExtensions.QueryPolicyName);

        group.MapGet("/{id:guid}", GetDocumentByIdAsync)
            .RequireRateLimiting(RateLimitingExtensions.QueryPolicyName);

        return app;
    }

    private static async Task<IResult> UploadDocumentAsync(
        IFormFile file,
        [FromForm] string? tags,
        [FromQuery] bool? sync,
        DocumentIngestionService ingestionService,
        CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            return ToProblemResult(Error.Validation("Upload.EmptyFile", "Yüklenecek dosya seçilmelidir."));
        }

        byte[]? contentBytes = await ReadBoundedBytesAsync(file, Document.MaxFileSizeBytes, cancellationToken);
        if (contentBytes is null)
        {
            return ToProblemResult(Error.PayloadTooLarge(
                "Upload.FileTooLarge",
                $"Dosya boyutu en fazla {Document.MaxFileSizeBytes / (1024 * 1024)} MB olabilir."));
        }

        List<string>? parsedTags = string.IsNullOrWhiteSpace(tags)
            ? null
            : tags.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

        var request = new IngestDocumentRequest(file.FileName, contentBytes, parsedTags);

        Result<IngestDocumentResponse> result = sync == true
            ? await ingestionService.IngestAsync(request, cancellationToken)
            : await ingestionService.EnqueueIngestionAsync(request, cancellationToken);

        if (result.IsFailure)
        {
            return ToProblemResult(result.Error);
        }

        if (result.Value.AlreadyExists)
        {
            return Results.Ok(result.Value);
        }

        return string.Equals(result.Value.Status, "Processing", StringComparison.OrdinalIgnoreCase)
            ? Results.Accepted($"/api/documents/{result.Value.Id}", result.Value)
            : Results.Created($"/api/documents/{result.Value.Id}", result.Value);
    }

    private static async Task<IResult> ListDocumentsAsync(
        DocumentIngestionService ingestionService,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<DocumentSummaryDto> documents = await ingestionService.ListAsync(cancellationToken);
        return Results.Ok(documents);
    }

    private static async Task<IResult> GetDocumentByIdAsync(
        Guid id,
        DocumentIngestionService ingestionService,
        CancellationToken cancellationToken)
    {
        Result<DocumentSummaryDto> result = await ingestionService.GetByIdAsync(id, cancellationToken);
        return result.IsSuccess ? Results.Ok(result.Value) : ToProblemResult(result.Error);
    }

    private static async Task<IResult> DeleteDocumentAsync(
        Guid id,
        DocumentIngestionService ingestionService,
        CancellationToken cancellationToken)
    {
        Result result = await ingestionService.DeleteAsync(id, cancellationToken);
        return result.IsSuccess ? Results.NoContent() : ToProblemResult(result.Error);
    }

    private static async Task<byte[]?> ReadBoundedBytesAsync(
        IFormFile file,
        long maxBytes,
        CancellationToken cancellationToken)
    {
        if (file.Length > maxBytes)
        {
            return null;
        }

        await using Stream stream = file.OpenReadStream();
        using var memory = new MemoryStream((int)Math.Min(file.Length, maxBytes));

        byte[] buffer = new byte[81_920];
        long totalRead = 0;

        while (true)
        {
            int read = await stream.ReadAsync(buffer, cancellationToken);
            if (read == 0)
            {
                break;
            }

            totalRead += read;
            if (totalRead > maxBytes)
            {
                return null;
            }

            memory.Write(buffer, 0, read);
        }

        return memory.ToArray();
    }

    private static IResult ToProblemResult(Error error)
    {
        int statusCode = error.Type switch
        {
            ErrorType.Validation => StatusCodes.Status400BadRequest,
            ErrorType.NotFound => StatusCodes.Status404NotFound,
            ErrorType.Conflict => StatusCodes.Status409Conflict,
            ErrorType.Unauthorized => StatusCodes.Status401Unauthorized,
            ErrorType.PayloadTooLarge => StatusCodes.Status413PayloadTooLarge,
            ErrorType.ExternalService => StatusCodes.Status502BadGateway,
            _ => StatusCodes.Status500InternalServerError
        };

        return Results.Problem(
            title: error.Code,
            detail: error.Message,
            statusCode: statusCode);
    }
}