using DocuPulse.Application.Abstractions;
using DocuPulse.Application.Options;
using DocuPulse.Application.Services;
using DocuPulse.Domain.Common;

namespace DocuPulse.UnitTests.Chunking;

public sealed class RecursiveTextChunkerTests
{
    private readonly RecursiveTextChunker _sut = new();

    [Fact]
    public void Chunk_PreservesPageNumberAndSectionTitle_ForShortSections()
    {
        var doc = new ParsedDocument(
            PageCount: 2,
            Sections:
            [
                new ParsedSection("Yıllık izin süresi 14 iş günüdür.", PageNumber: 1, SectionTitle: "İzin Politikası"),
                new ParsedSection("Uzaktan çalışma haftada 3 gün uygulanır.", PageNumber: 2, SectionTitle: "Çalışma Modeli")
            ]);

        Result<IReadOnlyList<TextChunkDraft>> result = _sut.Chunk(doc);

        Assert.True(result.IsSuccess);
        Assert.Equal(2, result.Value.Count);

        Assert.Equal(0, result.Value[0].ChunkIndex);
        Assert.Equal(1, result.Value[0].PageNumber);
        Assert.Equal("İzin Politikası", result.Value[0].SectionTitle);
        Assert.True(result.Value[0].TokenEstimate > 0);

        Assert.Equal(1, result.Value[1].ChunkIndex);
        Assert.Equal(2, result.Value[1].PageNumber);
        Assert.Equal("Çalışma Modeli", result.Value[1].SectionTitle);
    }

    [Fact]
    public void Chunk_SplitsLongTextWithOverlap_AndRespectsChunkSize()
    {
        string longText =
            "ERR-4092 hatası ödeme servisindeki geçici kota aşımını ifade eder. " +
            "Bu durumda istemci hemen pes etmemeli ve üstel bekleme uygulamalıdır. " +
            "İlk tekrar deneme 1 saniye sonra, ikinci deneme 2 saniye sonra yapılır. " +
            "Üçüncü deneme de başarısız olursa hata kullanıcıya raporlanır.";

        var doc = new ParsedDocument(
            PageCount: 1,
            Sections: [new ParsedSection(longText, PageNumber: null, SectionTitle: "Hata Kodları")]);

        var options = new ChunkingOptions
        {
            ChunkSize = 120,
            Overlap = 25,
            MaxChunksPerDocument = 50
        };

        Result<IReadOnlyList<TextChunkDraft>> result = _sut.Chunk(doc, options);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value.Count >= 3);
        Assert.All(result.Value, chunk =>
        {
            Assert.True(chunk.Content.Length <= options.ChunkSize);
            Assert.Equal("Hata Kodları", chunk.SectionTitle);
        });

        // 1. parçanın sonundaki son kelime, overlap sayesinde 2. parçanın başında taşınmış olmalı
        string lastWordOfFirstChunk = result.Value[0].Content.Split(' ', StringSplitOptions.RemoveEmptyEntries).Last();
        Assert.Contains(lastWordOfFirstChunk, result.Value[1].Content);
    }

    [Fact]
    public void Chunk_HandlesContinuousLongTokenWithoutSpaces_Safely()
    {
        string noSpaces = new('A', 210);
        var doc = new ParsedDocument(1, [new ParsedSection(noSpaces, PageNumber: 1, SectionTitle: null)]);
        var options = new ChunkingOptions { ChunkSize = 60, Overlap = 10, MaxChunksPerDocument = 20 };

        Result<IReadOnlyList<TextChunkDraft>> result = _sut.Chunk(doc, options);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value.Count >= 4);
        Assert.All(result.Value, c => Assert.True(c.Content.Length <= options.ChunkSize));
    }

    [Fact]
    public void Chunk_ReturnsFailure_WhenMaxChunksPerDocumentExceeded()
    {
        string repeated = string.Join("\n\n", Enumerable.Repeat("Uzun bir teknik paragraf metni burada yer alıyor.", 20));
        var doc = new ParsedDocument(1, [new ParsedSection(repeated, PageNumber: 1, SectionTitle: null)]);
        var options = new ChunkingOptions { ChunkSize = 80, Overlap = 10, MaxChunksPerDocument = 3 };

        Result<IReadOnlyList<TextChunkDraft>> result = _sut.Chunk(doc, options);

        Assert.True(result.IsFailure);
        Assert.Equal("Chunking.MaxChunksExceeded", result.Error.Code);
    }

    [Fact]
    public void Chunk_ReturnsFailure_WhenDocumentHasNoExtractableText()
    {
        var doc = new ParsedDocument(1, [new ParsedSection("   \n\t  ", PageNumber: 1, SectionTitle: null)]);

        Result<IReadOnlyList<TextChunkDraft>> result = _sut.Chunk(doc);

        Assert.True(result.IsFailure);
        Assert.Equal("Chunking.EmptyContent", result.Error.Code);
    }
}