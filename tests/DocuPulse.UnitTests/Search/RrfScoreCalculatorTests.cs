using DocuPulse.Application.Services;

namespace DocuPulse.UnitTests.Search;

public sealed class RrfScoreCalculatorTests
{
    [Fact]
    public void ComputeScore_ReturnsExactSum_WhenPresentInBothChannels()
    {
        // 1/(60+1) + 1/(60+1) = 2/61
        double score = RrfScoreCalculator.ComputeScore(vectorRank: 1, ftsRank: 1, k: 60);

        Assert.Equal(2.0 / 61.0, score, precision: 6);
    }

    [Fact]
    public void ComputeScore_ReturnsSingleChannelScore_WhenOnlyInVector()
    {
        double score = RrfScoreCalculator.ComputeScore(vectorRank: 1, ftsRank: null, k: 60);

        Assert.Equal(1.0 / 61.0, score, precision: 6);
    }

    [Fact]
    public void Fuse_PromotesDocumentInBothChannels_AboveSingleChannelFirstPlace()
    {
        // Doc 10 sadece vektörde 1. (1/61 = 0.01639)
        // Doc 20 hem vektörde 2. hem FTS'de 2. (1/62 + 1/62 = 0.03226) -> 1. sıraya çıkmalı!
        // Doc 30 sadece FTS'de 1. (1/61 = 0.01639)
        long[] vectorRanked = [10, 20, 40];
        long[] ftsRanked = [30, 20, 50];

        IReadOnlyList<RrfFusionResult<long>> fused = RrfScoreCalculator.Fuse(vectorRanked, ftsRanked, k: 60, topK: 5);

        Assert.Equal(20, fused[0].Id);
        Assert.Equal(2, fused[0].VectorRank);
        Assert.Equal(2, fused[0].FtsRank);
        Assert.True(fused[0].RrfScore > fused[1].RrfScore);
    }

    [Fact]
    public void Fuse_RespectsTopKLimit()
    {
        long[] vectorRanked = [1, 2, 3, 4, 5];
        long[] ftsRanked = [6, 7, 8, 9, 10];

        IReadOnlyList<RrfFusionResult<long>> fused = RrfScoreCalculator.Fuse(vectorRanked, ftsRanked, k: 60, topK: 3);

        Assert.Equal(3, fused.Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    public void ComputeScore_Throws_WhenKIsNotPositive(int invalidK)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            RrfScoreCalculator.ComputeScore(vectorRank: 1, ftsRank: 1, k: invalidK));
    }
}