using System.ComponentModel;
using System.Text.Encodings.Web;
using System.Text.Json;
using DocuPulse.Application.Abstractions;
using DocuPulse.Application.Contracts;
using DocuPulse.Domain.Common;
using DocuPulse.Domain.Entities;
using DocuPulse.McpServer.Validation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;

namespace DocuPulse.McpServer.Resources;

[McpServerResourceType]
public sealed class DocumentResources
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true
    };

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<DocumentResources> _logger;

    public DocumentResources(
        IServiceScopeFactory scopeFactory,
        ILogger<DocumentResources> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    [McpServerResource(
        UriTemplate = "docupulse://documents",
        Name = "docupulse_documents_catalog",
        Title = "DocuPulse Doküman Kataloğu",
        MimeType = "application/json")]
    [Description("DocuPulse bilgi tabanında indekslenmiş tüm dokümanların salt-okunur JSON kataloğu.")]
    public async Task<string> GetAllDocumentsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
            IDocumentRepository repository = scope.ServiceProvider.GetRequiredService<IDocumentRepository>();

            IReadOnlyList<Document> docs = await repository.ListAsync(cancellationToken);
            List<DocumentSummaryDto> summaries = docs.Select(DocumentSummaryDto.FromDomain).ToList();

            return JsonSerializer.Serialize(new
            {
                uri = "docupulse://documents",
                totalDocuments = summaries.Count,
                documents = summaries
            }, JsonOptions);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "MCP docupulse://documents kaynağı okunurken hata oluştu.");
            return JsonSerializer.Serialize(new
            {
                error = new { code = "Mcp.ResourceReadFailed", message = "Doküman kataloğu okunamadı." }
            }, JsonOptions);
        }
    }

    [McpServerResource(
        UriTemplate = "docupulse://documents/{id}",
        Name = "docupulse_document_detail",
        Title = "DocuPulse Tekil Doküman Detayı",
        MimeType = "application/json")]
    [Description("Belirli bir UUID kimlikli dokümanın metadata bilgilerini JSON olarak döner.")]
    public async Task<string> GetDocumentByIdAsync(
        [Description("Dokümanın UUID kimliği.")] string id,
        CancellationToken cancellationToken = default)
    {
        Result<Guid> validatedId = McpInputValidator.ValidateDocumentId(id);
        if (validatedId.IsFailure)
        {
            return JsonSerializer.Serialize(new
            {
                error = new { code = validatedId.Error.Code, message = validatedId.Error.Message }
            }, JsonOptions);
        }

        try
        {
            await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
            IDocumentRepository repository = scope.ServiceProvider.GetRequiredService<IDocumentRepository>();

            Document? doc = await repository.GetByIdAsync(validatedId.Value, cancellationToken);
            if (doc is null)
            {
                return JsonSerializer.Serialize(new
                {
                    error = new { code = "Mcp.DocumentNotFound", message = $"'{validatedId.Value}' kimlikli doküman bulunamadı." }
                }, JsonOptions);
            }

            return JsonSerializer.Serialize(DocumentSummaryDto.FromDomain(doc), JsonOptions);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "MCP docupulse://documents/{DocumentId} kaynağı okunurken hata oluştu.", id);
            return JsonSerializer.Serialize(new
            {
                error = new { code = "Mcp.ResourceReadFailed", message = "Doküman detayı okunamadı." }
            }, JsonOptions);
        }
    }
}