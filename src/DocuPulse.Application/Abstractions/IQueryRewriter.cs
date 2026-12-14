using DocuPulse.Application.Contracts;

namespace DocuPulse.Application.Abstractions;

/// <summary>
/// Çok turlu sohbetlerde bağlama bağımlı takip sorularını ("2 tane mi var?", "Peki çözümü ne?")
/// arama motoru ve Redis Semantic Cache için tek başına anlamlı bir sorguya dönüştürür.
/// </summary>
public interface IQueryRewriter
{
    Task<string> RewriteAsync(
        string question,
        IReadOnlyList<ChatTurnDto>? history,
        CancellationToken cancellationToken = default);
}
