using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace DocuPulse.Infrastructure.AI;

public sealed class RetryingChatClient : DelegatingChatClient
{
    private readonly int _maxRetryAttempts;
    private readonly int _baseDelayMs;
    private readonly ILogger<RetryingChatClient> _logger;
    private readonly Func<TimeSpan, CancellationToken, Task> _delayAsync;

    public RetryingChatClient(
        IChatClient innerClient,
        int maxRetryAttempts,
        int baseDelayMs,
        ILogger<RetryingChatClient> logger,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null)
        : base(innerClient)
    {
        _maxRetryAttempts = Math.Max(0, maxRetryAttempts);
        _baseDelayMs = Math.Max(1, baseDelayMs);
        _logger = logger;
        _delayAsync = delayAsync ?? Task.Delay;
    }

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                return await base.GetResponseAsync(messages, options, cancellationToken);
            }
            catch (Exception ex) when (attempt < _maxRetryAttempts && AiRetryPolicy.IsTransient(ex, cancellationToken))
            {
                int retryNumber = attempt + 1;
                TimeSpan delay = AiRetryPolicy.CalculateDelay(retryNumber, _baseDelayMs, ex);

                _logger.LogWarning(
                    ex,
                    "AI chat isteği geçici hata aldı. Deneme {RetryNumber}/{MaxRetries} için {DelayMs}ms bekleniyor.",
                    retryNumber,
                    _maxRetryAttempts,
                    (int)delay.TotalMilliseconds);

                await _delayAsync(delay, cancellationToken);
            }
        }
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        for (int attempt = 0; ; attempt++)
        {
            bool hasYieldedAnyChunk = false;
            IAsyncEnumerator<ChatResponseUpdate>? enumerator = null;

            try
            {
                enumerator = base.GetStreamingResponseAsync(messages, options, cancellationToken)
                    .GetAsyncEnumerator(cancellationToken);

                while (true)
                {
                    bool movedNext;
                    try
                    {
                        movedNext = await enumerator.MoveNextAsync();
                    }
                    catch (Exception ex) when (
                        !hasYieldedAnyChunk &&
                        attempt < _maxRetryAttempts &&
                        AiRetryPolicy.IsTransient(ex, cancellationToken))
                    {
                        int retryNumber = attempt + 1;
                        TimeSpan delay = AiRetryPolicy.CalculateDelay(retryNumber, _baseDelayMs, ex);

                        _logger.LogWarning(
                            ex,
                            "AI streaming isteği ilk token öncesi geçici hata aldı. Deneme {RetryNumber}/{MaxRetries} için {DelayMs}ms bekleniyor.",
                            retryNumber,
                            _maxRetryAttempts,
                            (int)delay.TotalMilliseconds);

                        await _delayAsync(delay, cancellationToken);
                        goto NextAttempt;
                    }

                    if (!movedNext)
                    {
                        yield break;
                    }

                    hasYieldedAnyChunk = true;
                    yield return enumerator.Current;
                }
            }
            finally
            {
                if (enumerator is not null)
                {
                    await enumerator.DisposeAsync();
                }
            }

        NextAttempt:;
        }
    }
}