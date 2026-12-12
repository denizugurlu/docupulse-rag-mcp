using DocuPulse.Application.Abstractions;
using DocuPulse.Application.Contracts;
using DocuPulse.Application.Security;
using DocuPulse.Domain.Common;
using DocuPulse.Domain.Entities;
using DocuPulse.Domain.ValueObjects;
using Microsoft.Extensions.AI;

namespace DocuPulse.Application.Services;

public sealed class DocumentIngestionService
{
    private const int EmbeddingBatchSize = 20;

    private readonly DocumentUploadValidator _uploadValidator;
    private readonly IReadOnlyDictionary<string, IDocumentParser> _parsers;
    private readonly ITextChunker _chunker;
    private readonly IEmbeddingGenerator<string, Embedding<float>> _embeddingGenerator;
    private readonly IDocumentRepository _documentRepository;
    private readonly ISemanticCacheService _semanticCache;
    private readonly IAiModelInfo _modelInfo;

    public DocumentIngestionService(
        DocumentUploadValidator uploadValidator,
        IEnumerable<IDocumentParser> parsers,
        ITextChunker chunker,
        IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
        IDocumentRepository documentRepository,
        ISemanticCacheService semanticCache,
        IAiModelInfo modelInfo)
    {
        _uploadValidator = uploadValidator;
        _parsers = parsers.ToDictionary(p => p.SupportedContentType, StringComparer.OrdinalIgnoreCase);
        _chunker = chunker;
        _embeddingGenerator = embeddingGenerator;
        _documentRepository = documentRepository;
        _semanticCache = semanticCache;
        _modelInfo = modelInfo;
    }

    public async Task<Result<IngestDocumentResponse>> IngestAsync(
        IngestDocumentRequest request,
        CancellationToken cancellationToken = default)
    {
        // 1. Uzantı, magic-byte (%PDF-), 10 MB boyut ve UTF-8 güvenlik doğrulaması
        Result<ValidatedDocumentFile> validation = _uploadValidator.Validate(request.FileName, request.Content.Span);
        if (validation.IsFailure)
        {
            return validation.Error;
        }

        // 2. Opsiyonel etiketleri doğrula ve normalize et
        var domainTags = new List<DocumentTag>();
        if (request.Tags is not null)
        {
            foreach (string rawTag in request.Tags.Where(t => !string.IsNullOrWhiteSpace(t)))
            {
                Result<DocumentTag> tagResult = DocumentTag.Create(rawTag);
                if (tagResult.IsFailure)
                {
                    return tagResult.Error;
                }

                domainTags.Add(tagResult.Value);
            }
        }

        // 3. SHA-256 içerik parmak izi + aktif embedding modeli ile idempotency kontrolü
        ContentHash contentHash = ContentHash.FromBytes(request.Content.Span);
        Document? existing = await _documentRepository.FindByHashAndModelAsync(
            contentHash,
            _modelInfo.EmbeddingModel,
            cancellationToken);

        if (existing is not null)
        {
            return ToResponse(existing, alreadyExists: true);
        }

        // 4. İçerik türüne uygun parser'ı seç (PdfPig veya Markdown)
        if (!_parsers.TryGetValue(validation.Value.ContentType, out IDocumentParser? parser))
        {
            return Error.Validation(
                "Ingestion.ParserNotFound",
                $"'{validation.Value.ContentType}' türü için doküman okuyucu bulunamadı.");
        }

        Result<ParsedDocument> parsedResult = parser.Parse(request.Content);
        if (parsedResult.IsFailure)
        {
            return parsedResult.Error;
        }

        // 5. Paragraf/cümle/başlık farkındalıklı Recursive Text Chunking (+ max chunk DoS sınırı)
        Result<IReadOnlyList<TextChunkDraft>> chunksResult = _chunker.Chunk(parsedResult.Value);
        if (chunksResult.IsFailure)
        {
            return chunksResult.Error;
        }

        IReadOnlyList<TextChunkDraft> drafts = chunksResult.Value;

        // 6. Domain Document nesnesini oluştur
        Result<Document> docResult = Document.Create(
            fileName: validation.Value.SafeFileName,
            contentType: validation.Value.ContentType,
            fileSizeBytes: request.Content.Length,
            contentSha256: contentHash,
            pageCount: parsedResult.Value.PageCount,
            embeddingModel: _modelInfo.EmbeddingModel,
            tags: domainTags);

        if (docResult.IsFailure)
        {
            return docResult.Error;
        }

        Document document = docResult.Value;

        // 7. Parçaları 20'şerli toplu gruplar (batch) hâlinde 768-dim vektöre çevir
        var domainChunks = new List<DocumentChunk>(drafts.Count);

        for (int offset = 0; offset < drafts.Count; offset += EmbeddingBatchSize)
        {
            int count = Math.Min(EmbeddingBatchSize, drafts.Count - offset);
            var batchDrafts = drafts.Skip(offset).Take(count).ToList();
            var batchInputs = batchDrafts.Select(BuildEmbeddingInput).ToList();

            GeneratedEmbeddings<Embedding<float>> generated = await _embeddingGenerator.GenerateAsync(
                batchInputs,
                cancellationToken: cancellationToken);

            if (generated.Count != batchDrafts.Count)
            {
                return Error.ExternalService(
                    "Ingestion.EmbeddingCountMismatch",
                    $"Embedding sayısı parça sayısıyla eşleşmedi (beklenen: {batchDrafts.Count}, gelen: {generated.Count}).");
            }

            for (int i = 0; i < batchDrafts.Count; i++)
            {
                TextChunkDraft draft = batchDrafts[i];
                Result<DocumentChunk> chunkEntity = DocumentChunk.Create(
                    documentId: document.Id,
                    chunkIndex: draft.ChunkIndex,
                    content: draft.Content,
                    tokenEstimate: draft.TokenEstimate,
                    embeddingModel: _modelInfo.EmbeddingModel,
                    embedding: generated[i].Vector,
                    pageNumber: draft.PageNumber,
                    sectionTitle: draft.SectionTitle);

                if (chunkEntity.IsFailure)
                {
                    return chunkEntity.Error;
                }

                domainChunks.Add(chunkEntity.Value);
            }
        }

        // 8. Dokümanı Ready olarak işaretle ve tek atomik PostgreSQL transaction'ında kaydet
        Result readyResult = document.MarkReady(domainChunks.Count);
        if (readyResult.IsFailure)
        {
            return readyResult.Error;
        }

        await _documentRepository.SaveWithChunksAsync(document, domainChunks, cancellationToken);

        // 9. Bilgi tabanı güncellendi -> Redis Semantic Cache versiyonunu artır (bayat yanıtları önle)
        await _semanticCache.InvalidateAsync(cancellationToken);

        return ToResponse(document, alreadyExists: false);
    }

    public async Task<IReadOnlyList<DocumentSummaryDto>> ListAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<Document> documents = await _documentRepository.ListAsync(cancellationToken);
        return documents.Select(DocumentSummaryDto.FromDomain).ToList();
    }

    public async Task<Result<DocumentSummaryDto>> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        Document? document = await _documentRepository.GetByIdAsync(id, cancellationToken);
        if (document is null)
        {
            return Error.NotFound("Document.NotFound", $"'{id}' kimlikli doküman bulunamadı.");
        }

        return DocumentSummaryDto.FromDomain(document);
    }

    public async Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        bool deleted = await _documentRepository.DeleteAsync(id, cancellationToken);
        if (!deleted)
        {
            return Result.Failure(Error.NotFound("Document.NotFound", $"'{id}' kimlikli doküman bulunamadı."));
        }

        // Silinen dokümana ait yanıtlar önbellekten dönmesin diye cache versiyonunu artır
        await _semanticCache.InvalidateAsync(cancellationToken);

        return Result.Success();
    }

    private static string BuildEmbeddingInput(TextChunkDraft draft) =>
        string.IsNullOrWhiteSpace(draft.SectionTitle)
            ? draft.Content
            : $"{draft.SectionTitle}\n\n{draft.Content}";

    private static IngestDocumentResponse ToResponse(Document doc, bool alreadyExists) => new(
        Id: doc.Id,
        FileName: doc.FileName,
        ContentType: doc.ContentType,
        FileSizeBytes: doc.FileSizeBytes,
        PageCount: doc.PageCount,
        ChunkCount: doc.ChunkCount,
        Tags: doc.Tags.Select(t => t.Value).ToList(),
        EmbeddingModel: doc.EmbeddingModel,
        AlreadyExists: alreadyExists,
        CreatedAt: doc.CreatedAt);
}