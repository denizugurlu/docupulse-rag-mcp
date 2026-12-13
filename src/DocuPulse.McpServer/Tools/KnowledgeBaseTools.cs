using System.ComponentModel;
using System.Text.Encodings.Web;
using System.Text.Json;
using DocuPulse.Application.Abstractions;
using DocuPulse.Application.Contracts;
using DocuPulse.Application.Services;
using DocuPulse.Domain.Common;
using DocuPulse.Domain.Entities;
using DocuPulse.McpServer.Validation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Server;

namespace DocuPulse.McpServer.Tools;

[McpServerToolType]
public sealed class KnowledgeBaseTools
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false
    };

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<KnowledgeBaseTools> _logger;

    public KnowledgeBaseTools(
        IServiceScopeFactory scopeFactory,
        ILogger<KnowledgeBaseTools> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    [McpServerTool(Name = "search_knowledge_base", ReadOnly = true, Idempotent = true, Destructive = false)]
    [Description("DocuPulse bilgi tabanında Hybrid Search (pgvector + Full-Text + RRF) ile doküman parçalarını arar ve kaynak/sayfa bilgisiyle döner.")]
    public async Task<string> SearchKnowledgeBaseAsync(
        [Description("Aranacak soru, kavram veya tam hata kodu (2-500 karakter).")] string query,
        [Description("Döndürülecek maksimum parça sayısı (1-15, varsayılan: 5).")] int topK = 5,
        [Description("Opsiyonel filtre: doküman UUID'si veya dosya adı parçası (ör. 'api_error_codes').")] string? documentFilter = null,
        CancellationToken cancellationToken = default)
    {
        Result<ValidatedSearchArgs> validated = McpInputValidator.ValidateSearch(query, topK, documentFilter);
        if (validated.IsFailure)
        {
            return SerializeError(validated.Error.Code, validated.Error.Message);
        }

        try
        {
            await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
            HybridSearchService searchService = scope.ServiceProvider.GetRequiredService<HybridSearchService>();

            Result<HybridSearchResponse> result = await searchService.SearchAsync(
                new HybridSearchRequest(
                    Query: validated.Value.Query,
                    TopK: validated.Value.TopK,
                    DocumentFilter: validated.Value.DocumentFilter),
                cancellationToken);

            if (result.IsFailure)
            {
                return SerializeError(result.Error.Code, result.Error.Message);
            }

            var payload = new
            {
                query = result.Value.Query,
                returnedCount = result.Value.ReturnedCount,
                embeddingModel = result.Value.EmbeddingModel,
                results = result.Value.Results.Select(r => new
                {
                    documentId = r.DocumentId,
                    fileName = r.FileName,
                    chunkIndex = r.ChunkIndex,
                    pageNumber = r.PageNumber,
                    sectionTitle = r.SectionTitle,
                    citation = CitationDto.FromRetrievedChunk(r).FormatLabel(),
                    rrfScore = Math.Round(r.RrfScore, 5),
                    content = r.Content
                })
            };

            return JsonSerializer.Serialize(payload, JsonOptions);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "MCP search_knowledge_base çağrısı sırasında hata oluştu.");
            return SerializeError("Mcp.SearchFailed", "Bilgi tabanı araması sırasında beklenmeyen bir hata oluştu.");
        }
    }

    [McpServerTool(Name = "list_documents", ReadOnly = true, Idempotent = true, Destructive = false)]
    [Description("DocuPulse bilgi tabanında indekslenmiş tüm dokümanları metadata bilgileriyle listeler.")]
    public async Task<string> ListDocumentsAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
            IDocumentRepository repository = scope.ServiceProvider.GetRequiredService<IDocumentRepository>();

            IReadOnlyList<Document> docs = await repository.ListAsync(cancellationToken);
            List<DocumentSummaryDto> summaries = docs.Select(DocumentSummaryDto.FromDomain).ToList();

            return JsonSerializer.Serialize(new
            {
                totalDocuments = summaries.Count,
                documents = summaries
            }, JsonOptions);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "MCP list_documents çağrısı sırasında hata oluştu.");
            return SerializeError("Mcp.ListFailed", "Doküman listesi alınırken beklenmeyen bir hata oluştu.");
        }
    }

    [McpServerTool(Name = "get_document_chunk", ReadOnly = true, Idempotent = true, Destructive = false)]
    [Description("Belirli bir dokümanın istenen indeksli parçasının (chunk) tam içeriğini getirir.")]
    public async Task<string> GetDocumentChunkAsync(
        [Description("Dokümanın UUID kimliği (list_documents aracından alınabilir).")] string documentId,
        [Description("0'dan başlayan parça indeksi (chunkIndex).")] int chunkIndex,
        CancellationToken cancellationToken = default)
    {
        Result<ValidatedChunkArgs> validated = McpInputValidator.ValidateGetChunk(documentId, chunkIndex);
        if (validated.IsFailure)
        {
            return SerializeError(validated.Error.Code, validated.Error.Message);
        }

        try
        {
            await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
            IDocumentRepository repository = scope.ServiceProvider.GetRequiredService<IDocumentRepository>();

            Document? doc = await repository.GetByIdAsync(validated.Value.DocumentId, cancellationToken);
            if (doc is null)
            {
                return SerializeError("Mcp.DocumentNotFound", $"'{validated.Value.DocumentId}' kimlikli doküman bulunamadı.");
            }

            DocumentChunk? chunk = await repository.GetChunkAsync(
                validated.Value.DocumentId,
                validated.Value.ChunkIndex,
                cancellationToken);

            if (chunk is null)
            {
                return SerializeError(
                    "Mcp.ChunkNotFound",
                    $"'{doc.FileName}' dokümanında #{validated.Value.ChunkIndex} numaralı parça bulunamadı.");
            }

            return JsonSerializer.Serialize(new
            {
                documentId = doc.Id,
                fileName = doc.FileName,
                chunkIndex = chunk.ChunkIndex,
                totalChunks = doc.ChunkCount,
                pageNumber = chunk.PageNumber,
                sectionTitle = chunk.SectionTitle,
                tokenEstimate = chunk.TokenEstimate,
                content = chunk.Content
            }, JsonOptions);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "MCP get_document_chunk çağrısı sırasında hata oluştu.");
            return SerializeError("Mcp.ChunkReadFailed", "Doküman parçası okunurken beklenmeyen bir hata oluştu.");
        }
    }

    private static string SerializeError(string code, string message) =>
        JsonSerializer.Serialize(new { error = new { code, message } }, JsonOptions);
}