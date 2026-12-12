namespace DocuPulse.Application.Abstractions;

public interface IAiModelInfo
{
    string Provider { get; }
    string ChatModel { get; }
    string EmbeddingModel { get; }
    int VectorDimensions { get; }
}