using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace DocuPulse.Application.Observability;

public static class DocuPulseTelemetry
{
    public const string ActivitySourceName = "DocuPulse.Rag";
    public const string MeterName = "DocuPulse.Metrics";

    public static readonly ActivitySource ActivitySource = new(ActivitySourceName, "1.0.0");
    public static readonly Meter Meter = new(MeterName, "1.0.0");

    public static readonly Counter<long> RequestsCounter = Meter.CreateCounter<long>(
        name: "docupulse.rag.requests",
        unit: "{request}",
        description: "Toplam RAG sorgu sayısı (kanal, durum ve sağlayıcı kırılımlı).");

    public static readonly Counter<long> CacheHitsCounter = Meter.CreateCounter<long>(
        name: "docupulse.rag.cache.hits",
        unit: "{hit}",
        description: "Redis Semantic Cache isabet (HIT) sayısı.");

    public static readonly Counter<long> CacheMissesCounter = Meter.CreateCounter<long>(
        name: "docupulse.rag.cache.misses",
        unit: "{miss}",
        description: "Redis Semantic Cache ıskalama (MISS) sayısı.");

    public static readonly Histogram<double> LatencyHistogram = Meter.CreateHistogram<double>(
        name: "docupulse.rag.latency.ms",
        unit: "ms",
        description: "Uçtan uca RAG sorgu süresi (milisaniye).");

    public static readonly Counter<long> PromptTokensCounter = Meter.CreateCounter<long>(
        name: "docupulse.llm.tokens.prompt",
        unit: "{token}",
        description: "LLM çağrılarında tüketilen toplam prompt (giriş) token sayısı.");

    public static readonly Counter<long> CompletionTokensCounter = Meter.CreateCounter<long>(
        name: "docupulse.llm.tokens.completion",
        unit: "{token}",
        description: "LLM çağrılarında üretilen toplam completion (çıkış) token sayısı.");

    public static void RecordQueryOutcome(
        string channel,
        string status,
        string provider,
        bool cacheHit,
        double latencyMs,
        int? promptTokens,
        int? completionTokens)
    {
        RequestsCounter.Add(
            1,
            new KeyValuePair<string, object?>("channel", channel),
            new KeyValuePair<string, object?>("status", status),
            new KeyValuePair<string, object?>("provider", provider));

        if (cacheHit)
        {
            CacheHitsCounter.Add(1, new KeyValuePair<string, object?>("provider", provider));
        }
        else
        {
            CacheMissesCounter.Add(1, new KeyValuePair<string, object?>("provider", provider));
        }

        LatencyHistogram.Record(
            latencyMs,
            new KeyValuePair<string, object?>("cache_hit", cacheHit),
            new KeyValuePair<string, object?>("channel", channel));

        if (promptTokens is > 0)
        {
            PromptTokensCounter.Add(promptTokens.Value, new KeyValuePair<string, object?>("provider", provider));
        }

        if (completionTokens is > 0)
        {
            CompletionTokensCounter.Add(completionTokens.Value, new KeyValuePair<string, object?>("provider", provider));
        }
    }
}