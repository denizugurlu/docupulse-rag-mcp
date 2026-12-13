using DocuPulse.Domain.Entities;

namespace DocuPulse.Application.Abstractions;

public interface IRagQueryLogRepository
{
    Task InsertAsync(RagQueryLog log, CancellationToken cancellationToken = default);
}