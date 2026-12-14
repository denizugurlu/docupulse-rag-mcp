using System.Diagnostics;
using DocuPulse.Application.Abstractions;
using DocuPulse.Application.Contracts;
using DocuPulse.Application.Observability;
using DocuPulse.Application.Services;

namespace DocuPulse.Api.Background;

/// <summary>
/// Channel&lt;T&gt; kuyruğundaki doküman indeksleme işlerini arka planda tüketen Hosted Worker.
/// Her iş için temiz bir DI scope açar, OpenTelemetry span'ı kaydeder ve hata durumunda host'u düşürmez.
/// </summary>
public sealed class DocumentIngestionWorker(
    IDocumentIngestionQueue queue,
    IServiceScopeFactory scopeFactory,
    ILogger<DocumentIngestionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("DocumentIngestionWorker başlatıldı; Channel<T> kuyruğu dinleniyor.");

        await foreach (DocumentIngestionJob job in queue.ReadAllAsync(stoppingToken))
        {
            using Activity? activity = DocuPulseTelemetry.ActivitySource.StartActivity("rag.ingestion.background_worker");
            activity?.SetTag("document.id", job.DocumentId.ToString());
            activity?.SetTag("document.file_name", job.FileName);
            activity?.SetTag("document.chunk_count", job.Drafts.Count);

            Stopwatch watch = Stopwatch.StartNew();

            try
            {
                await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
                DocumentIngestionService ingestionService = scope.ServiceProvider.GetRequiredService<DocumentIngestionService>();

                await ingestionService.ProcessQueuedJobAsync(job, stoppingToken);

                watch.Stop();
                activity?.SetTag("ingestion.status", "Ready");
                logger.LogInformation(
                    "Arka plan doküman indeksleme tamamlandı: {FileName} ({DocumentId}), {ChunkCount} parça, {ElapsedMs} ms.",
                    job.FileName,
                    job.DocumentId,
                    job.Drafts.Count,
                    watch.ElapsedMilliseconds);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(
                    "Uygulama kapanırken doküman indeksleme yarıda kesildi: {FileName} ({DocumentId}).",
                    job.FileName,
                    job.DocumentId);
                break;
            }
            catch (Exception ex)
            {
                watch.Stop();
                activity?.SetTag("ingestion.status", "Failed");
                logger.LogError(
                    ex,
                    "Arka plan doküman indeksleme başarısız oldu: {FileName} ({DocumentId}), {ElapsedMs} ms.",
                    job.FileName,
                    job.DocumentId,
                    watch.ElapsedMilliseconds);
            }
        }
    }
}
