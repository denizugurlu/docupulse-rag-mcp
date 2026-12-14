using System.Runtime.CompilerServices;
using System.Threading.Channels;
using DocuPulse.Application.Abstractions;
using DocuPulse.Application.Contracts;

namespace DocuPulse.Infrastructure.Background;

/// <summary>
/// Sınırlı kapasiteli (bounded) .NET Channel&lt;T&gt; tabanlı bellek içi doküman işleme kuyruğu.
/// FullMode.Wait + TryWrite ile kuyruk dolduğunda anında backpressure (false) döner, RAM taşmasını önler.
/// </summary>
public sealed class ChannelDocumentIngestionQueue : IDocumentIngestionQueue
{
    public const int DefaultCapacity = 50;

    private readonly Channel<DocumentIngestionJob> _channel;
    private int _pendingCount;

    public ChannelDocumentIngestionQueue(int capacity = DefaultCapacity)
    {
        if (capacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), "Kuyruk kapasitesi pozitif olmalıdır.");
        }

        _channel = Channel.CreateBounded<DocumentIngestionJob>(new BoundedChannelOptions(capacity)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait
        });
    }

    public int PendingCount => Math.Max(0, Volatile.Read(ref _pendingCount));

    public bool TryEnqueue(DocumentIngestionJob job)
    {
        ArgumentNullException.ThrowIfNull(job);

        if (!_channel.Writer.TryWrite(job))
        {
            return false;
        }

        Interlocked.Increment(ref _pendingCount);
        return true;
    }

    public async IAsyncEnumerable<DocumentIngestionJob> ReadAllAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (DocumentIngestionJob job in _channel.Reader.ReadAllAsync(cancellationToken))
        {
            Interlocked.Decrement(ref _pendingCount);
            yield return job;
        }
    }

    public void Complete() => _channel.Writer.TryComplete();
}
