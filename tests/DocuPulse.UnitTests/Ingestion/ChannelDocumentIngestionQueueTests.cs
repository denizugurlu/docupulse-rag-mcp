using DocuPulse.Application.Abstractions;
using DocuPulse.Application.Contracts;
using DocuPulse.Infrastructure.Background;

namespace DocuPulse.UnitTests.Ingestion;

public sealed class ChannelDocumentIngestionQueueTests
{
    [Fact]
    public async Task TryEnqueue_AndReadAllAsync_PreservesFifoOrderAndPendingCount()
    {
        var queue = new ChannelDocumentIngestionQueue(capacity: 4);
        var job1 = CreateJob("first.md");
        var job2 = CreateJob("second.md");

        Assert.True(queue.TryEnqueue(job1));
        Assert.True(queue.TryEnqueue(job2));
        Assert.Equal(2, queue.PendingCount);

        queue.Complete();

        var received = new List<DocumentIngestionJob>();
        await foreach (DocumentIngestionJob job in queue.ReadAllAsync(CancellationToken.None))
        {
            received.Add(job);
        }

        Assert.Equal(2, received.Count);
        Assert.Equal("first.md", received[0].FileName);
        Assert.Equal("second.md", received[1].FileName);
        Assert.Equal(0, queue.PendingCount);
    }

    [Fact]
    public void TryEnqueue_WhenQueueIsFull_ReturnsFalseForBackpressure()
    {
        var queue = new ChannelDocumentIngestionQueue(capacity: 2);

        Assert.True(queue.TryEnqueue(CreateJob("doc1.md")));
        Assert.True(queue.TryEnqueue(CreateJob("doc2.md")));
        Assert.False(queue.TryEnqueue(CreateJob("doc3.md")));
        Assert.Equal(2, queue.PendingCount);
    }

    [Fact]
    public void Constructor_WithNonPositiveCapacity_ThrowsArgumentOutOfRangeException()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ChannelDocumentIngestionQueue(capacity: 0));
    }

    private static DocumentIngestionJob CreateJob(string fileName) => new(
        DocumentId: Guid.NewGuid(),
        FileName: fileName,
        Drafts: [new TextChunkDraft(0, null, "Başlık", "Örnek içerik", 4)]);
}
