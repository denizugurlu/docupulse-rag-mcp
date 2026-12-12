using DocuPulse.Application.Abstractions;
using DocuPulse.Application.Contracts;
using DocuPulse.Application.Options;
using DocuPulse.Domain.Common;
using DocuPulse.Domain.Entities;
using DocuPulse.Domain.ValueObjects;
using Microsoft.Extensions.AI;

namespace DocuPulse.Application.Services;

public sealed class HybridSearchService
{
    public const int MinQueryLength = 2;
    public const int MaxQueryLength = 500;

    private readonly IEmbeddingGenerator<string, Embedding<float>> _embeddingGenerator;
    private readonly IHybridSearchRepository _searchRepository;
    private readonly IAiModelInfo _modelInfo;
    private readonly RetrievalOptions _options;

    public HybridSearchService(
        IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
        IHybridSearchRepository searchRepository,
        IAiModelInfo modelInfo,
        RetrievalOptions? options = null)
    {
        _embeddingGenerator = embeddingGenerator;
        _searchRepository = searchRepository;
        _modelInfo = modelInfo;
        _options = options ?? new RetrievalOptions();
    }

    public async Task<Result<HybridSearchResponse>> SearchAsync(
        HybridSearchRequest request,
        CancellationToken cancellationToken = default)
    {
        Result<string> normalizedQuery = ValidateQuery(request.Query);
        if (normalizedQuery.IsFailure)
        {
            return normalizedQuery.Error;
        }

        // Sorguyu 768 boyutlu anlam vektörüne çevir
        GeneratedEmbeddings<Embedding<float>> embeddings = await _embeddingGenerator.GenerateAsync(
            [normalizedQuery.Value],
            cancellationToken: cancellationToken);

        ReadOnlyMemory<float> queryVector = embeddings[0].Vector;

        Result<IReadOnlyList<RetrievedChunkDto>> chunksResult = await SearchWithEmbeddingAsync(
            queryText: normalizedQuery.Value,
            queryEmbedding: queryVector,
            topK: request.TopK,
            documentFilter: request.DocumentFilter,
            tagFilter: request.TagFilter,
            cancellationToken: cancellationToken);

        if (chunksResult.IsFailure)
        {
            return chunksResult.Error;
        }

        return new HybridSearchResponse(
            Query: normalizedQuery.Value,
            ReturnedCount: chunksResult.Value.Count,
            EmbeddingModel: _modelInfo.EmbeddingModel,
            Results: chunksResult.Value);
    }

    /// <summary>
    /// Embedding vektörü zaten üretilmişse (ör. Faz 6 Redis Semantic Cache MISS sonrası)
    /// ikinci kez embedding çağrısı yapmadan doğrudan PostgreSQL Hybrid RRF araması yapar.
    /// </summary>
    public async Task<Result<IReadOnlyList<RetrievedChunkDto>>> SearchWithEmbeddingAsync(
        string queryText,
        ReadOnlyMemory<float> queryEmbedding,
        int? topK = null,
        string? documentFilter = null,
        string? tagFilter = null,
        CancellationToken cancellationToken = default)
    {
        Result<string> normalizedQuery = ValidateQuery(queryText);
        if (normalizedQuery.IsFailure)
        {
            return normalizedQuery.Error;
        }

        if (queryEmbedding.Length != DocumentChunk.ExpectedVectorDimensions)
        {
            return Error.Validation(
                "Search.InvalidEmbeddingDimensions",
                $"Sorgu vektörü tam {DocumentChunk.ExpectedVectorDimensions} boyutlu olmalıdır.");
        }

        int resolvedTopK = topK ?? _options.DefaultTopK;
        if (resolvedTopK < 1 || resolvedTopK > _options.MaxTopK)
        {
            return Error.Validation(
                "Search.InvalidTopK",
                $"topK değeri 1 ile {_options.MaxTopK} arasında olmalıdır (gelen: {resolvedTopK}).");
        }

        string? normalizedTag = null;
        if (!string.IsNullOrWhiteSpace(tagFilter))
        {
            Result<DocumentTag> tagResult = DocumentTag.Create(tagFilter);
            if (tagResult.IsFailure)
            {
                return tagResult.Error;
            }

            normalizedTag = tagResult.Value.Value;
        }

        (Guid? documentId, string? fileNamePattern) = ResolveDocumentFilter(documentFilter);

        var query = new HybridSearchQuery(
            QueryText: normalizedQuery.Value,
            QueryEmbedding: queryEmbedding,
            EmbeddingModel: _modelInfo.EmbeddingModel,
            CandidateLimit: _options.CandidateLimit,
            RrfK: _options.RrfK,
            TopK: resolvedTopK,
            MinCosineSimilarity: _options.MinCosineSimilarity,
            MinRrfScore: _options.MinRrfScore,
            DocumentId: documentId,
            FileNamePattern: fileNamePattern,
            Tag: normalizedTag);

        IReadOnlyList<RetrievedChunkDto> results = await _searchRepository.SearchAsync(query, cancellationToken);
        return Result.Success(results);
    }

    public static (Guid? DocumentId, string? FileNamePattern) ResolveDocumentFilter(string? rawFilter)
    {
        if (string.IsNullOrWhiteSpace(rawFilter))
        {
            return (null, null);
        }

        string trimmed = rawFilter.Trim();

        // Geçerli UUID ise doğrudan document_id üzerinden filtrele
        if (Guid.TryParse(trimmed, out Guid docId))
        {
            return (docId, null);
        }

        // Değilse dosya adına göre güvenli ILIKE deseni üret (%, _, \ karakterlerini kaçışla)
        string escaped = trimmed
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal);

        return (null, $"%{escaped}%");
    }

    private static Result<string> ValidateQuery(string? rawQuery)
    {
        if (string.IsNullOrWhiteSpace(rawQuery))
        {
            return Error.Validation("Search.QueryEmpty", "Arama sorgusu boş olamaz.");
        }

        string trimmed = rawQuery.Trim();
        if (trimmed.Length < MinQueryLength || trimmed.Length > MaxQueryLength)
        {
            return Error.Validation(
                "Search.QueryLengthInvalid",
                $"Arama sorgusu {MinQueryLength} ile {MaxQueryLength} karakter arasında olmalıdır.");
        }

        return trimmed;
    }
}