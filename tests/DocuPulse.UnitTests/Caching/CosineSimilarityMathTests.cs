using DocuPulse.Infrastructure.Caching;

namespace DocuPulse.UnitTests.Caching;

public sealed class CosineSimilarityMathTests
{
    [Fact]
    public void Compute_ReturnsOne_ForIdenticalVectors()
    {
        float[] v = [0.25f, -0.5f, 0.75f, 1.0f];

        double similarity = CosineSimilarityMath.Compute(v, v);

        Assert.Equal(1.0, similarity, precision: 6);
    }

    [Fact]
    public void Compute_ReturnsZero_ForOrthogonalVectors()
    {
        float[] a = [1.0f, 0.0f, 0.0f];
        float[] b = [0.0f, 1.0f, 0.0f];

        double similarity = CosineSimilarityMath.Compute(a, b);

        Assert.Equal(0.0, similarity, precision: 6);
    }

    [Fact]
    public void Compute_ReturnsNegativeOne_ForOppositeVectors()
    {
        float[] a = [1.0f, 2.0f];
        float[] b = [-1.0f, -2.0f];

        double similarity = CosineSimilarityMath.Compute(a, b);

        Assert.Equal(-1.0, similarity, precision: 6);
    }

    [Fact]
    public void Compute_DistinguishesAboveAndBelow094CacheThreshold()
    {
        float[] query = [1.0f, 0.1f, 0.0f];
        float[] veryClose = [1.0f, 0.15f, 0.0f]; // çok yakın soru -> >= 0.94 (HIT)
        float[] different = [0.5f, 0.8f, 0.6f];  // farklı soru -> < 0.94 (MISS)

        double hitScore = CosineSimilarityMath.Compute(query, veryClose);
        double missScore = CosineSimilarityMath.Compute(query, different);

        Assert.True(hitScore >= 0.94, $"Beklenen >= 0.94, gelen: {hitScore}");
        Assert.True(missScore < 0.94, $"Beklenen < 0.94, gelen: {missScore}");
    }

    [Fact]
    public void Normalize_ProducesUnitVectors_WhereDotProductEqualsCompute()
    {
        float[] a = [3.0f, 4.0f, 5.0f];
        float[] b = [1.0f, 2.0f, 6.0f];

        float[] unitA = CosineSimilarityMath.Normalize(a);
        float[] unitB = CosineSimilarityMath.Normalize(b);

        double expected = CosineSimilarityMath.Compute(a, b);
        double fastDot = CosineSimilarityMath.DotProduct(unitA, unitB);

        Assert.Equal(expected, fastDot, precision: 5);
    }
}