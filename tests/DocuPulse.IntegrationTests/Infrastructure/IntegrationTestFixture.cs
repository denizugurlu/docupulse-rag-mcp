using Dapper;
using Npgsql;
using Pgvector;
using Pgvector.Dapper;
using StackExchange.Redis;
using Testcontainers.PostgreSql;
using Testcontainers.Redis;

namespace DocuPulse.IntegrationTests.Infrastructure;

[CollectionDefinition(Name)]
public sealed class IntegrationTestCollection : ICollectionFixture<IntegrationTestFixture>
{
    public const string Name = "DocuPulseIntegration";
}

public sealed class IntegrationTestFixture : IAsyncLifetime
{
    private static int _handlerRegistered;

    private readonly PostgreSqlContainer _postgresContainer = new PostgreSqlBuilder("pgvector/pgvector:pg16")
        .WithDatabase("docupulse_test")
        .WithUsername("docupulse_test")
        .WithPassword("docupulse_test_pw")
        .Build();

    private readonly RedisContainer _redisContainer = new RedisBuilder("redis:7-alpine")
        .Build();

    public NpgsqlDataSource DataSource { get; private set; } = null!;
    public IConnectionMultiplexer Redis { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        if (Interlocked.Exchange(ref _handlerRegistered, 1) == 0)
        {
            SqlMapper.AddTypeHandler(new VectorTypeHandler());
        }

        // PostgreSQL (pgvector) ve Redis konteynerlerini paralel başlat
        await Task.WhenAll(_postgresContainer.StartAsync(), _redisContainer.StartAsync());

        // Gerçek db/init.sql dosyasını bul ve test veritabanına uygula
        string initSql = await File.ReadAllTextAsync(FindInitSqlPath());

        var builder = new NpgsqlDataSourceBuilder(_postgresContainer.GetConnectionString());
        builder.UseVector();
        DataSource = builder.Build();

        await using (NpgsqlConnection conn = await DataSource.OpenConnectionAsync())
        {
            await conn.ExecuteAsync(initSql);
        }

        // vector tipi oluşturulduktan sonra Npgsql tip eşlemesini yenilemek için DataSource'u taze kur
        await DataSource.DisposeAsync();
        var refreshedBuilder = new NpgsqlDataSourceBuilder(_postgresContainer.GetConnectionString());
        refreshedBuilder.UseVector();
        DataSource = refreshedBuilder.Build();

        Redis = await ConnectionMultiplexer.ConnectAsync($"{_redisContainer.GetConnectionString()},allowAdmin=true");
    }

    public async Task ResetStateAsync()
    {
        await using NpgsqlConnection conn = await DataSource.OpenConnectionAsync();
        await conn.ExecuteAsync("TRUNCATE TABLE documents, rag_query_logs RESTART IDENTITY CASCADE;");

        foreach (System.Net.EndPoint endpoint in Redis.GetEndPoints())
        {
            await Redis.GetServer(endpoint).FlushDatabaseAsync();
        }
    }

    public async Task DisposeAsync()
    {
        if (Redis is not null)
        {
            await Redis.CloseAsync();
            Redis.Dispose();
        }

        if (DataSource is not null)
        {
            await DataSource.DisposeAsync();
        }

        await Task.WhenAll(_postgresContainer.DisposeAsync().AsTask(), _redisContainer.DisposeAsync().AsTask());
    }

    private static string FindInitSqlPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            string candidate = Path.Combine(dir.FullName, "db", "init.sql");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new FileNotFoundException("Repo kökünde db/init.sql bulunamadı.");
    }
}