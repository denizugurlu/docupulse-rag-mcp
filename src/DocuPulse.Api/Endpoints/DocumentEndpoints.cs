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

        group.MapPost("/", UploadDocumentAsync)
            .DisableAntiforgery();

        group.MapGet("/", ListDocumentsAsync);
        group.MapGet("/{id:guid}", GetDocumentByIdAsync);
        group.MapDelete("/{id:guid}", DeleteDocumentAsync);

        return app;
    }

    private static async Task<IResult> UploadDocumentAsync(
        IFormFile file,
        [FromForm] string? tags,
        DocumentIngestionService ingestionService,
        CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
        {
            return ToProblemResult(Error.Validation("Upload.EmptyFile", "Yüklenecek dosya seçilmelidir."));
        }

        // Bellek DoS koruması: dosya 10 MB'ı aşıyorsa daha tamamını RAM'e almadan durdur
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

        Result<IngestDocumentResponse> result = await ingestionService.IngestAsync(
            new IngestDocumentRequest(file.FileName, contentBytes, parsedTags),
            cancellationToken);

        if (result.IsFailure)
        {
            return ToProblemResult(result.Error);
        }

        // Aynı SHA-256 + embedding modeliyle zaten varsa 200 OK (idempotent), yeniyse 201 Created
        return result.Value.AlreadyExists
            ? Results.Ok(result.Value)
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