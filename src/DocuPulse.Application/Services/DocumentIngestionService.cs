using DocuPulse.Application.Abstractions;
using DocuPulse.Application.Contracts;
using DocuPulse.Application.Security;
using DocuPulse.Domain.Common;
using DocuPulse.Domain.Entities;
using DocuPulse.Domain.Enums;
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
    private readonly IDocumentIngestionQueue? _ingestionQueue;

    public DocumentIngestionService(
        DocumentUploadValidator uploadValidator,
        IEnumerable<IDocumentParser> parsers,
        ITextChunker chunker,
        IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator,
        IDocumentRepository documentRepository,
        ISemanticCacheService semanticCache,
        IAiModelInfo modelInfo,
        IDocumentIngestionQueue? ingestionQueue = null)
    {
        _uploadValidator = uploadValidator;
        _parsers = parsers.ToDictionary(p => p.SupportedContentType, StringComparer.OrdinalIgnoreCase);
        _chunker = chunker;
        _embeddingGenerator = embeddingGenerator;
        _documentRepository = documentRepository;
        _semanticCache = semanticCache;
        _modelInfo = modelInfo;
        _ingestionQueue = ingestionQueue;
    }

    /// <summary>
    /// Dosyayı doğrulayıp parçalara ayırdıktan sonra PostgreSQL'e Processing durumunda kaydeder
    /// ve ağır embedding işlemini Channel&lt;T&gt; arka plan kuyruğuna bırakarak anında döner (202 Accepted).
    /// </summary>
    public async Task<Result<IngestDocumentResponse>> EnqueueIngestionAsync(
        IngestDocumentRequest request,
        CancellationToken cancellationToken = default)
    {
        if (_ingestionQueue is null)
        {
            return await IngestAsync(request, cancellationToken);
        }

        Result<PreparedIngestion> prepared = await PrepareAsync(request, cancellationToken);
        if (prepared.IsFailure)
        {
            return prepared.Error;
        }

        if (prepared.Value.ExistingDocument is not null)
        {
            return ToResponse(prepared.Value.ExistingDocument, alreadyExists: true);
        }

        Document document = prepared.Value.Document!;
        IReadOnlyList<TextChunkDraft> drafts = prepared.Value.Drafts!;

        await _documentRepository.InsertProcessingAsync(document, cancellationToken);

        var job = new DocumentIngestionJob(document.Id, document.FileName, drafts);
        if (!_ingestionQueue.TryEnqueue(job))
        {
            // Backpressure: kuyruk doluysa yetim Processing satırını temizle ve 502/503 döndür
            await _documentRepository.DeleteAsync(document.Id, CancellationToken.None);
            return Error.ExternalService(
                "Ingestion.QueueFull",
                "Doküman işleme kuyruğu şu an dolu. Lütfen birkaç saniye sonra tekrar deneyin.");
        }

        return ToResponse(document, alreadyExists: false);
    }

    /// <summary>
    /// Arka plan BackgroundService işçisi tarafından çağrılır: kuyruktaki işin embedding'lerini üretir,
    /// chunk'ları PostgreSQL'e yazar, durumu Ready yapar ve Redis önbelleğini temizler.
    /// </summary>
    public async Task ProcessQueuedJobAsync(
        DocumentIngestionJob job,
        CancellationToken cancellationToken = default)
    {
        try
        {
            Result<List<DocumentChunk>> chunksResult = await GenerateChunksWithEmbeddingsAsync(
                job.DocumentId,
                job.Drafts,
                cancellationToken);

            if (chunksResult.IsFailure)
            {
                await _documentRepository.MarkFailedAsync(job.DocumentId, CancellationToken.None);
                throw new InvalidOperationException($"{chunksResult.Error.Code}: {chunksResult.Error.Message}");
            }

            bool completed = await _documentRepository.CompleteProcessingAsync(
                job.DocumentId,
                chunksResult.Value,
                cancellationToken);

            if (completed)
            {
                await _semanticCache.InvalidateAsync(cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await _documentRepository.MarkFailedAsync(job.DocumentId, CancellationToken.None);
            throw;
        }
        catch
        {
            await _documentRepository.MarkFailedAsync(job.DocumentId, CancellationToken.None);
            throw;
        }
    }

    public async Task<Result<IngestDocumentResponse>> IngestAsync(
        IngestDocumentRequest request,
        CancellationToken cancellationToken = default)
    {
        Result<PreparedIngestion> prepared = await PrepareAsync(request, cancellationToken);
        if (prepared.IsFailure)
        {
            return prepared.Error;
        }

        if (prepared.Value.ExistingDocument is not null)
        {
            return ToResponse(prepared.Value.ExistingDocument, alreadyExists: true);
        }

        Document document = prepared.Value.Document!;
        IReadOnlyList<TextChunkDraft> drafts = prepared.Value.Drafts!;

        // Parçaları 20'şerli toplu gruplar (batch) hâlinde 768-dim vektöre çevir
        Result<List<DocumentChunk>> chunksResult = await GenerateChunksWithEmbeddingsAsync(
            document.Id,
            drafts,
            cancellationToken);

        if (chunksResult.IsFailure)
        {
            return chunksResult.Error;
        }

        List<DocumentChunk> domainChunks = chunksResult.Value;

        // Dokümanı Ready olarak işaretle ve tek atomik PostgreSQL transaction'ında kaydet
        Result readyResult = document.MarkReady(domainChunks.Count);
        if (readyResult.IsFailure)
        {
            return readyResult.Error;
        }

        await _documentRepository.SaveWithChunksAsync(document, domainChunks, cancellationToken);

        // Bilgi tabanı güncellendi -> Redis Semantic Cache versiyonunu artır (bayat yanıtları önle)
        await _semanticCache.InvalidateAsync(cancellationToken);

        return ToResponse(document, alreadyExists: false);
    }

    private async Task<Result<PreparedIngestion>> PrepareAsync(
        IngestDocumentRequest request,
        CancellationToken cancellationToken)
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
            if (existing.Status == DocumentStatus.Failed)
            {
                // Önceki denemede Failed kalmış belge yeniden yüklendiğinde temizleyip tekrar işle
                await _documentRepository.DeleteAsync(existing.Id, cancellationToken);
            }
            else
            {
                return new PreparedIngestion(ExistingDocument: existing, Document: null, Drafts: null);
            }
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

        // 6. Domain Document nesnesini Processing durumunda oluştur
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

        return new PreparedIngestion(ExistingDocument: null, Document: docResult.Value, Drafts: chunksResult.Value);
    }

    private async Task<Result<List<DocumentChunk>>> GenerateChunksWithEmbeddingsAsync(
        Guid documentId,
        IReadOnlyList<TextChunkDraft> drafts,
        CancellationToken cancellationToken)
    {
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
                    documentId: documentId,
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

        return domainChunks;
    }

    private sealed record PreparedIngestion(
        Document? ExistingDocument,
        Document? Document,
        IReadOnlyList<TextChunkDraft>? Drafts);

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
        CreatedAt: doc.CreatedAt,
        Status: doc.Status.ToString());
}