using DocuPulse.Application.Contracts;

namespace DocuPulse.Application.Abstractions;

/// <summary>
/// Asenkron doküman indeksleme işleri için sınırlı kapasiteli (bounded) kuyruk sözleşmesi.
/// Varsayılan olarak .NET System.Threading.Channels kullanır; çoklu replica gerekirse
/// aynı sözleşme RabbitMQ veya Redis Streams ile değiştirilebilir.
/// </summary>
public interface IDocumentIngestionQueue
{
    int PendingCount { get; }

    bool TryEnqueue(DocumentIngestionJob job);

    IAsyncEnumerable<DocumentIngestionJob> ReadAllAsync(CancellationToken cancellationToken);
}
