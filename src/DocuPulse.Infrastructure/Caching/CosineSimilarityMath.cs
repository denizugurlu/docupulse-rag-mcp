namespace DocuPulse.Infrastructure.Caching;

public static class CosineSimilarityMath
{
    /// <summary>
    /// İki vektör arasındaki Kosinüs Benzerliğini (-1.0 .. +1.0) hesaplar:
    /// cos(A, B) = (A · B) / (||A|| * ||B||)
    /// </summary>
    public static double Compute(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        if (a.Length == 0 || a.Length != b.Length)
        {
            throw new ArgumentException("Vektörler boş olamaz ve aynı boyutta olmalıdır.");
        }

        double dot = 0.0;
        double normA = 0.0;
        double normB = 0.0;

        for (int i = 0; i < a.Length; i++)
        {
            double va = a[i];
            double vb = b[i];
            dot += va * vb;
            normA += va * va;
            normB += vb * vb;
        }

        if (normA <= 0.0 || normB <= 0.0)
        {
            return 0.0;
        }

        double similarity = dot / (Math.Sqrt(normA) * Math.Sqrt(normB));
        return Math.Clamp(similarity, -1.0, 1.0);
    }

    /// <summary>
    /// Vektörü uzunluğu 1.0 olacak şekilde (L2 normalize) ölçekler.
    /// Birim vektörlerde Cosine Similarity doğrudan nokta çarpımına (DotProduct) eşittir.
    /// </summary>
    public static float[] Normalize(ReadOnlySpan<float> vector)
    {
        if (vector.IsEmpty)
        {
            return [];
        }

        double sumSquares = 0.0;
        for (int i = 0; i < vector.Length; i++)
        {
            double v = vector[i];
            sumSquares += v * v;
        }

        float[] result = new float[vector.Length];
        if (sumSquares <= 0.0)
        {
            return result;
        }

        float invNorm = (float)(1.0 / Math.Sqrt(sumSquares));
        for (int i = 0; i < vector.Length; i++)
        {
            result[i] = vector[i] * invNorm;
        }

        return result;
    }

    /// <summary>
    /// Önceden Normalize edilmiş iki birim vektörün hızlı nokta çarpımı (= Cosine Similarity).
    /// </summary>
    public static double DotProduct(ReadOnlySpan<float> unitA, ReadOnlySpan<float> unitB)
    {
        if (unitA.Length == 0 || unitA.Length != unitB.Length)
        {
            throw new ArgumentException("Vektörler boş olamaz ve aynı boyutta olmalıdır.");
        }

        double dot = 0.0;
        for (int i = 0; i < unitA.Length; i++)
        {
            dot += (double)unitA[i] * unitB[i];
        }

        return Math.Clamp(dot, -1.0, 1.0);
    }
}
