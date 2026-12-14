using DocuPulse.Application.Abstractions;
using DocuPulse.Application.Contracts;
using DocuPulse.Application.Options;

namespace DocuPulse.Application.Services;

/// <summary>
/// Small-to-Big (Neighbor Window) bağlam genişletici:
/// Hybrid Search tarafından bulunan yüksek isabetli küçük parçaların aynı belgedeki ±N komşu parçalarını
/// tek batch sorguyla çeker, token bütçesi sınırını aşmadan doğal okuma sırasında birleştirir.
/// </summary>
public sealed class NeighborChunkExpander(
    IHybridSearchRepository repository,
    RetrievalOptions? options = null)
{
    private readonly RetrievalOptions _options = options ?? new RetrievalOptions();

    public async Task<IReadOnlyList<RetrievedChunkDto>> ExpandAsync(
        IReadOnlyList<RetrievedChunkDto> primaryChunks,
        CancellationToken cancellationToken = default)
    {
        if (primaryChunks.Count == 0 || _options.NeighborWindow <= 0)
        {
            return primaryChunks;
        }

        int maxTotal = Math.Max(primaryChunks.Count, _options.MaxExpandedChunks);
        int remainingBudget = maxTotal - primaryChunks.Count;
        if (remainingBudget <= 0)
        {
            return primaryChunks;
        }

        var existingKeys = new HashSet<ChunkWindowKey>(
            primaryChunks.Select(c => new ChunkWindowKey(c.DocumentId, c.ChunkIndex)));

        // Öncelik en yüksek RRF skorlu birincil parçalara verilir
        var neighborKeysToFetch = new List<ChunkWindowKey>();
        var plannedKeys = new HashSet<ChunkWindowKey>(existingKeys);

        foreach (RetrievedChunkDto primary in primaryChunks)
        {
            for (int offset = 1; offset <= _options.NeighborWindow; offset++)
            {
                if (neighborKeysToFetch.Count >= remainingBudget)
                {
                    break;
                }

                // Önce bir önceki (-offset), sonra bir sonraki (+offset) komşuyu iste
                if (primary.ChunkIndex - offset >= 0)
                {
                    var prevKey = new ChunkWindowKey(primary.DocumentId, primary.ChunkIndex - offset);
                    if (plannedKeys.Add(prevKey))
                    {
                        neighborKeysToFetch.Add(prevKey);
                    }
                }

                if (neighborKeysToFetch.Count >= remainingBudget)
                {
                    break;
                }

                var nextKey = new ChunkWindowKey(primary.DocumentId, primary.ChunkIndex + offset);
                if (plannedKeys.Add(nextKey))
                {
                    neighborKeysToFetch.Add(nextKey);
                }
            }

            if (neighborKeysToFetch.Count >= remainingBudget)
            {
                break;
            }
        }

        if (neighborKeysToFetch.Count == 0)
        {
            return primaryChunks;
        }

        IReadOnlyList<RetrievedChunkDto> fetchedNeighbors = await repository.GetNeighborChunksAsync(
            neighborKeysToFetch,
            cancellationToken);

        if (fetchedNeighbors.Count == 0)
        {
            return primaryChunks;
        }

        // Aynı belgedeki parçaları belge öncelik sırasını (en yüksek RRF) koruyarak kendi içinde chunk_index ASC diz
        var documentOrder = new Dictionary<Guid, int>();
        for (int i = 0; i < primaryChunks.Count; i++)
        {
            documentOrder.TryAdd(primaryChunks[i].DocumentId, i);
        }

        var mergedByKey = new Dictionary<ChunkWindowKey, RetrievedChunkDto>();
        foreach (RetrievedChunkDto primary in primaryChunks)
        {
            mergedByKey[new ChunkWindowKey(primary.DocumentId, primary.ChunkIndex)] = primary;
        }

        foreach (RetrievedChunkDto neighbor in fetchedNeighbors)
        {
            var key = new ChunkWindowKey(neighbor.DocumentId, neighbor.ChunkIndex);
            mergedByKey.TryAdd(key, neighbor);
        }

        return mergedByKey.Values
            .OrderBy(c => documentOrder.GetValueOrDefault(c.DocumentId, int.MaxValue))
            .ThenBy(c => c.ChunkIndex)
            .ToList();
    }
}
