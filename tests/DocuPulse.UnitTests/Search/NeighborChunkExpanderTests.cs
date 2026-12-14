using DocuPulse.Application.Abstractions;
using DocuPulse.Application.Contracts;
using DocuPulse.Application.Options;
using DocuPulse.Application.Services;

namespace DocuPulse.UnitTests.Search;

public sealed class NeighborChunkExpanderTests
{
    [Fact]
    public async Task ExpandAsync_WhenWindowIsZero_SkipsRepositoryAndReturnsOriginal()
    {
        var repo = new FakeSearchRepo([]);
        var expander = new NeighborChunkExpander(repo, new RetrievalOptions { NeighborWindow = 0 });
        var docId = Guid.NewGuid();
        var primary = new List<RetrievedChunkDto> { MakeChunk(docId, 5, 0.032) };

        IReadOnlyList<RetrievedChunkDto> result = await expander.ExpandAsync(primary);

        Assert.Single(result);
        Assert.Equal(0, repo.NeighborCalls);
    }

    [Fact]
    public async Task ExpandAsync_WithWindowOne_FetchesNeighborsInSingleBatchAndSortsNaturally()
    {
        var docId = Guid.NewGuid();
        var repo = new FakeSearchRepo(
        [
            MakeChunk(docId, 4, 0.0),
            MakeChunk(docId, 6, 0.0)
        ]);

        var expander = new NeighborChunkExpander(repo, new RetrievalOptions { NeighborWindow = 1, MaxExpandedChunks = 12 });
        var primary = new List<RetrievedChunkDto> { MakeChunk(docId, 5, 0.032) };

        IReadOnlyList<RetrievedChunkDto> result = await expander.ExpandAsync(primary);

        Assert.Equal(1, repo.NeighborCalls);
        Assert.Equal([4, 5, 6], result.Select(c => c.ChunkIndex).ToArray());
        Assert.Equal(0.032, result[1].RrfScore); // Birincil parçanın RRF skoru korunmalı
    }

    [Fact]
    public async Task ExpandAsync_DoesNotRequestNegativeOrAlreadyRetrievedIndices()
    {
        var docId = Guid.NewGuid();
        var repo = new FakeSearchRepo([MakeChunk(docId, 2, 0.0)]);
        var expander = new NeighborChunkExpander(repo, new RetrievalOptions { NeighborWindow = 1, MaxExpandedChunks = 12 });

        // #0 ve #1 zaten birincil sonuçlarda var -> sadece #2 istenmeli (-1 asla istenmemeli)
        var primary = new List<RetrievedChunkDto>
        {
            MakeChunk(docId, 0, 0.031),
            MakeChunk(docId, 1, 0.025)
        };

        IReadOnlyList<RetrievedChunkDto> result = await expander.ExpandAsync(primary);

        Assert.Single(repo.LastRequestedKeys);
        Assert.Equal(new ChunkWindowKey(docId, 2), repo.LastRequestedKeys[0]);
        Assert.Equal([0, 1, 2], result.Select(c => c.ChunkIndex).ToArray());
    }

    [Fact]
    public async Task ExpandAsync_RespectsMaxExpandedChunksBudget()
    {
        var doc1 = Guid.NewGuid();
        var doc2 = Guid.NewGuid();
        var repo = new FakeSearchRepo(
        [
            MakeChunk(doc1, 4, 0.0),
            MakeChunk(doc1, 6, 0.0),
            MakeChunk(doc2, 9, 0.0),
            MakeChunk(doc2, 11, 0.0)
        ]);

        // 2 birincil parça + bütçe max 3 => sadece 1 komşu eklenmeli (en yüksek RRF'li doc1'in komşusu)
        var expander = new NeighborChunkExpander(repo, new RetrievalOptions { NeighborWindow = 1, MaxExpandedChunks = 3 });
        var primary = new List<RetrievedChunkDto>
        {
            MakeChunk(doc1, 5, 0.032),
            MakeChunk(doc2, 10, 0.016)
        };

        IReadOnlyList<RetrievedChunkDto> result = await expander.ExpandAsync(primary);

        Assert.Equal(3, result.Count);
        Assert.Single(repo.LastRequestedKeys);
        Assert.Equal(doc1, repo.LastRequestedKeys[0].DocumentId);
    }

    private static RetrievedChunkDto MakeChunk(Guid docId, int index, double rrf) => new(
        ChunkId: index + 1,
        DocumentId: docId,
        FileName: "rapor.pdf",
        ChunkIndex: index,
        PageNumber: 1,
        SectionTitle: null,
        Content: $"Parça #{index} içeriği",
        CosineSimilarity: rrf > 0 ? 0.7 : 0.0,
        FtsRankScore: 0.0,
        RrfScore: rrf);

    private sealed class FakeSearchRepo(IReadOnlyList<RetrievedChunkDto> neighbors) : IHybridSearchRepository
    {
        public int NeighborCalls { get; private set; }
        public IReadOnlyList<ChunkWindowKey> LastRequestedKeys { get; private set; } = [];

        public Task<IReadOnlyList<RetrievedChunkDto>> SearchAsync(
            HybridSearchQuery query,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<RetrievedChunkDto>>([]);

        public Task<IReadOnlyList<RetrievedChunkDto>> GetNeighborChunksAsync(
            IReadOnlyList<ChunkWindowKey> keys,
            CancellationToken cancellationToken = default)
        {
            NeighborCalls++;
            LastRequestedKeys = keys;

            var keySet = keys.ToHashSet();
            IReadOnlyList<RetrievedChunkDto> matched = neighbors
                .Where(n => keySet.Contains(new ChunkWindowKey(n.DocumentId, n.ChunkIndex)))
                .ToList();

            return Task.FromResult(matched);
        }
    }
}
