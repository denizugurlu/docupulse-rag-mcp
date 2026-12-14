using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace DocuPulse.Infrastructure.AI;

public sealed class RetryingEmbeddingGenerator : DelegatingEmbeddingGenerator<string, Embedding<float>>
{
    private readonly int _maxRetryAttempts;
    private readonly int _baseDelayMs;
    private readonly ILogger<RetryingEmbeddingGenerator> _logger;
    private readonly Func<TimeSpan, CancellationToken, Task> _delayAsync;

    public RetryingEmbeddingGenerator(
        IEmbeddingGenerator<string, Embedding<float>> innerGenerator,
        int maxRetryAttempts,
        int baseDelayMs,
        ILogger<RetryingEmbeddingGenerator> logger,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null)
        : base(innerGenerator)
    {
        _maxRetryAttempts = Math.Max(0, maxRetryAttempts);
        _baseDelayMs = Math.Max(1, baseDelayMs);
        _logger = logger;
        _delayAsync = delayAsync ?? Task.Delay;
    }

    public override async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
        IEnumerable<string> values,
        EmbeddingGenerationOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        // IEnumerable birden fazla denemede yeniden okunabilsin diye bir kez listeye al
        IReadOnlyList<string> inputList = values as IReadOnlyList<string> ?? values.ToList();

        for (int attempt = 0; ; attempt++)
        {
            try
            {
                return await base.GenerateAsync(inputList, options, cancellationToken);
            }
            catch (Exception ex) when (attempt < _maxRetryAttempts && AiRetryPolicy.IsTransient(ex, cancellationToken))
            {
                int retryNumber = attempt + 1;
                TimeSpan delay = AiRetryPolicy.CalculateDelay(retryNumber, _baseDelayMs, ex);

                _logger.LogWarning(
                    ex,
                    "AI embedding isteği geçici hata aldı. Deneme {RetryNumber}/{MaxRetries} için {DelayMs}ms bekleniyor.",
                    retryNumber,
                    _maxRetryAttempts,
                    (int)delay.TotalMilliseconds);

                await _delayAsync(delay, cancellationToken);
            }
        }
    }
}