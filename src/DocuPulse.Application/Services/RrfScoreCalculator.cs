namespace DocuPulse.Application.Services;

public sealed record RrfFusionResult<TId>(
    TId Id,
    int? VectorRank,
    int? FtsRank,
    double RrfScore);

public static class RrfScoreCalculator
{
    public const int DefaultK = 60;

    /// Tek bir belge için Reciprocal Rank Fusion (RRF) puanını hesaplar:
    /// RRF(d) = 1 / (k + vectorRank) + 1 / (k + ftsRank).
    /// Sıralamalar 1-bazlıdır (1 = en iyi sonuç); ilgili kanalda yoksa null verilir.
    public static double ComputeScore(int? vectorRank, int? ftsRank, int k = DefaultK)
    {
        if (k <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(k), "RRF sabiti (k) pozitif olmalıdır.");
        }

        if (vectorRank is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(vectorRank), "Sıra 1-bazlı pozitif bir sayı olmalıdır.");
        }

        if (ftsRank is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(ftsRank), "Sıra 1-bazlı pozitif bir sayı olmalıdır.");
        }

        double vectorContribution = vectorRank.HasValue ? 1.0 / (k + vectorRank.Value) : 0.0;
        double ftsContribution = ftsRank.HasValue ? 1.0 / (k + ftsRank.Value) : 0.0;

        return vectorContribution + ftsContribution;
    }

    /// Vektör ve Full-Text sıralı kimlik listelerini RRF puanına göre birleştirip en iyi TopK sonucu döner.
    public static IReadOnlyList<RrfFusionResult<TId>> Fuse<TId>(
        IReadOnlyList<TId> vectorRankedIds,
        IReadOnlyList<TId> ftsRankedIds,
        int k = DefaultK,
        int topK = 5)
        where TId : notnull
    {
        if (k <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(k), "RRF sabiti (k) pozitif olmalıdır.");
        }

        if (topK <= 0)
        {
            return [];
        }

        var vectorRanks = new Dictionary<TId, int>(vectorRankedIds.Count);
        for (int i = 0; i < vectorRankedIds.Count; i++)
        {
            vectorRanks.TryAdd(vectorRankedIds[i], i + 1);
        }

        var ftsRanks = new Dictionary<TId, int>(ftsRankedIds.Count);
        for (int i = 0; i < ftsRankedIds.Count; i++)
        {
            ftsRanks.TryAdd(ftsRankedIds[i], i + 1);
        }

        var allIds = new HashSet<TId>(vectorRanks.Keys);
        allIds.UnionWith(ftsRanks.Keys);

        var results = new List<RrfFusionResult<TId>>(allIds.Count);
        foreach (TId id in allIds)
        {
            int? vRank = vectorRanks.TryGetValue(id, out int vr) ? vr : null;
            int? fRank = ftsRanks.TryGetValue(id, out int fr) ? fr : null;
            double score = ComputeScore(vRank, fRank, k);

            results.Add(new RrfFusionResult<TId>(id, vRank, fRank, score));
        }

        return results
            .OrderByDescending(r => r.RrfScore)
            .ThenBy(r => r.VectorRank ?? int.MaxValue)
            .ThenBy(r => r.FtsRank ?? int.MaxValue)
            .Take(topK)
            .ToList();
    }
}