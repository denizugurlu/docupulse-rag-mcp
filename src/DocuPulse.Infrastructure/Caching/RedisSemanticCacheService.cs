using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DocuPulse.Application.Abstractions;
using DocuPulse.Application.Contracts;
using DocuPulse.Application.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace DocuPulse.Infrastructure.Caching;

public sealed class RedisSemanticCacheService : ISemanticCacheService
{
    public const string VersionKey = "docupulse:cache:version";

    private readonly IConnectionMultiplexer _redis;
    private readonly SemanticCacheOptions _options;
    private readonly ILogger<RedisSemanticCacheService> _logger;

    public RedisSemanticCacheService(
        IConnectionMultiplexer redis,
        IOptions<SemanticCacheOptions> options,
        ILogger<RedisSemanticCacheService> logger)
    {
        _redis = redis;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<SemanticCacheHit?> TryGetAsync(
        ReadOnlyMemory<float> queryEmbedding,
        SemanticCacheScope scope,
        CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled || queryEmbedding.IsEmpty)
        {
            return null;
        }

        try
        {
            IDatabase db = _redis.GetDatabase();
            string scopeKey = await BuildVersionedScopeKeyAsync(db, scope);

            RedisValue[] rawEntries = await db.ListRangeAsync(scopeKey, 0, _options.MaxEntriesPerScope - 1);
            if (rawEntries.Length == 0)
            {
                return null;
            }

            float[] queryUnit = CosineSimilarityMath.Normalize(queryEmbedding.Span);
            SemanticCacheHit? bestHit = null;

            foreach (RedisValue raw in rawEntries)
            {
                if (raw.IsNullOrEmpty)
                {
                    continue;
                }

                CachedSemanticEntry? entry = JsonSerializer.Deserialize<CachedSemanticEntry>((string)raw!);
                if (entry is null || string.IsNullOrEmpty(entry.UnitVectorBase64))
                {
                    continue;
                }

                float[] cachedUnit = DecodeVector(entry.UnitVectorBase64);
                if (cachedUnit.Length != queryUnit.Length)
                {
                    continue;
                }

                double similarity = CosineSimilarityMath.DotProduct(queryUnit, cachedUnit);
                if (similarity >= _options.SimilarityThreshold &&
                    (bestHit is null || similarity > bestHit.Similarity))
                {
                    bestHit = new SemanticCacheHit(entry.Answer, entry.Citations, similarity);
                }
            }

            return bestHit;
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException)
        {
            // Zarif bozulma (Graceful Degradation): Redis geçici erişilemezse RAG akışı MISS gibi devam eder
            _logger.LogWarning(ex, "Redis Semantic Cache okunamadı; sorgu MISS olarak devam edecek.");
            return null;
        }
    }

    public async Task SetAsync(
        ReadOnlyMemory<float> queryEmbedding,
        SemanticCacheScope scope,
        string answer,
        IReadOnlyList<CitationDto> citations,
        CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled || queryEmbedding.IsEmpty || string.IsNullOrWhiteSpace(answer))
        {
            return;
        }

        try
        {
            IDatabase db = _redis.GetDatabase();
            string scopeKey = await BuildVersionedScopeKeyAsync(db, scope);

            float[] unitVector = CosineSimilarityMath.Normalize(queryEmbedding.Span);
            var entry = new CachedSemanticEntry(
                UnitVectorBase64: EncodeVector(unitVector),
                Answer: answer,
                Citations: citations);

            string serialized = JsonSerializer.Serialize(entry);

            // En güncel kaydı başa ekle, listeyi MaxEntriesPerScope ile sınırla ve TTL yenile
            await db.ListLeftPushAsync(scopeKey, serialized);
            await db.ListTrimAsync(scopeKey, 0, _options.MaxEntriesPerScope - 1);
            await db.KeyExpireAsync(scopeKey, TimeSpan.FromHours(_options.TtlHours));
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException)
        {
            _logger.LogWarning(ex, "Redis Semantic Cache kaydı yazılamadı.");
        }
    }

    public async Task InvalidateAsync(CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled)
        {
            return;
        }

        try
        {
            IDatabase db = _redis.GetDatabase();
            long newVersion = await db.StringIncrementAsync(VersionKey);
            _logger.LogInformation("Redis Semantic Cache geçersiz kılındı. Yeni versiyon: v{CacheVersion}", newVersion);
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException)
        {
            _logger.LogWarning(ex, "Redis Semantic Cache versiyonu artırılamadı.");
        }
    }

    private static async Task<string> BuildVersionedScopeKeyAsync(IDatabase db, SemanticCacheScope scope)
    {
        // Anahtar henüz yoksa varsayılan 0'dır; ilk INCR çağrısı onu 1'e çıkarır ve v0 kayıtları anında geçersizleşir
        RedisValue versionVal = await db.StringGetAsync(VersionKey);
        long version = versionVal.HasValue && long.TryParse(versionVal.ToString(), out long parsed)
            ? parsed
            : 0;

        string rawScope = string.Join('|',
            scope.EmbeddingModel.Trim().ToLowerInvariant(),
            scope.ChatModel.Trim().ToLowerInvariant(),
            scope.TopK,
            scope.DocumentFilter?.Trim().ToLowerInvariant() ?? string.Empty,
            scope.TagFilter?.Trim().ToLowerInvariant() ?? string.Empty);

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(rawScope));
        string scopeHash = Convert.ToHexStringLower(hash)[..16];

        return $"docupulse:sc:v{version}:{scopeHash}";
    }

    private static string EncodeVector(float[] vector)
    {
        ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes(vector.AsSpan());
        return Convert.ToBase64String(bytes);
    }

    private static float[] DecodeVector(string base64)
    {
        byte[] bytes = Convert.FromBase64String(base64);
        ReadOnlySpan<float> floats = MemoryMarshal.Cast<byte, float>(bytes.AsSpan());
        return floats.ToArray();
    }

    private sealed record CachedSemanticEntry(
        string UnitVectorBase64,
        string Answer,
        IReadOnlyList<CitationDto> Citations);
}