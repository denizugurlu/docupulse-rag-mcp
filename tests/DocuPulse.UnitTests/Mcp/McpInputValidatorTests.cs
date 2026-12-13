using DocuPulse.Domain.Common;
using DocuPulse.McpServer.Validation;

namespace DocuPulse.UnitTests.Mcp;

public sealed class McpInputValidatorTests
{
    [Fact]
    public void ValidateSearch_ReturnsSuccess_ForValidArguments()
    {
        Result<ValidatedSearchArgs> result = McpInputValidator.ValidateSearch(
            query: "  ERR-4092 hatası nedir?  ",
            topK: 5,
            documentFilter: "  PROJE_TANIMI  ");

        Assert.True(result.IsSuccess);
        Assert.Equal("ERR-4092 hatası nedir?", result.Value.Query);
        Assert.Equal(5, result.Value.TopK);
        Assert.Equal("PROJE_TANIMI", result.Value.DocumentFilter);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(16)]
    [InlineData(100)]
    public void ValidateSearch_RejectsOutOfRangeTopK(int invalidTopK)
    {
        Result<ValidatedSearchArgs> result = McpInputValidator.ValidateSearch("ERR-4092", invalidTopK, null);

        Assert.True(result.IsFailure);
        Assert.Equal("Mcp.TopKOutOfRange", result.Error.Code);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("a")]
    public void ValidateSearch_RejectsEmptyOrTooShortQuery(string invalidQuery)
    {
        Result<ValidatedSearchArgs> result = McpInputValidator.ValidateSearch(invalidQuery, 5, null);

        Assert.True(result.IsFailure);
    }

    [Fact]
    public void ValidateSearch_RejectsQueryLongerThan500Chars()
    {
        string tooLong = new('x', 501);

        Result<ValidatedSearchArgs> result = McpInputValidator.ValidateSearch(tooLong, 5, null);

        Assert.True(result.IsFailure);
        Assert.Equal("Mcp.QueryLengthInvalid", result.Error.Code);
    }

    [Fact]
    public void ValidateGetChunk_ReturnsSuccess_ForValidGuidAndIndex()
    {
        Guid id = Guid.NewGuid();

        Result<ValidatedChunkArgs> result = McpInputValidator.ValidateGetChunk(id.ToString(), 3);

        Assert.True(result.IsSuccess);
        Assert.Equal(id, result.Value.DocumentId);
        Assert.Equal(3, result.Value.ChunkIndex);
    }

    [Theory]
    [InlineData("not-a-guid", 0, "Mcp.InvalidDocumentId")]
    [InlineData("00000000-0000-0000-0000-000000000000", 0, "Mcp.InvalidDocumentId")]
    [InlineData("cdb55e37-5ea6-4d73-9715-60b23ea22ade", -1, "Mcp.ChunkIndexOutOfRange")]
    [InlineData("cdb55e37-5ea6-4d73-9715-60b23ea22ade", 2500, "Mcp.ChunkIndexOutOfRange")]
    public void ValidateGetChunk_RejectsInvalidIdOrIndex(string rawId, int chunkIndex, string expectedCode)
    {
        Result<ValidatedChunkArgs> result = McpInputValidator.ValidateGetChunk(rawId, chunkIndex);

        Assert.True(result.IsFailure);
        Assert.Equal(expectedCode, result.Error.Code);
    }
}