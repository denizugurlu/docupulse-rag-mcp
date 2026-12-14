# DocuPulse — Production `.NET 10` Hybrid RAG & MCP Server

[![DocuPulse CI](https://github.com/denizugurlu/docupulse-rag-mcp/actions/workflows/ci.yml/badge.svg)](https://github.com/denizugurlu/docupulse-rag-mcp/actions/workflows/ci.yml)

[English](README.md) | **Türkçe**

**DocuPulse**, şirket içi teknik dokümanları (**PDF, Markdown**) bellek içinde doğrulayıp anlamsal sınırlarına göre parçalayan, **PostgreSQL `pgvector` (HNSW) + Full-Text Search (`tsvector` + GIN) + Reciprocal Rank Fusion (RRF)** ile yüksek isabetli arama yapan, yanıtları zorunlu kaynak gösterimiyle (**Citation**) **SSE (`text/event-stream`)** üzerinden kelime kelime akıtan ve aynı bilgi motorunu resmi C# SDK ile standart bir **MCP (Model Context Protocol) Sunucusu** olarak dış AI ajanlarına (**Antigravity, Cursor, VS Code, Claude Desktop**) açan üretim seviyesi bir `.NET 10` backend sistemidir.

---

## Temel Mühendislik Özellikleri

- **Çift Giriş Noktalı Tek Çekirdek:** `DocuPulse.Api` (ASP.NET Core Minimal API + SSE Streaming + `/health`) ve `DocuPulse.McpServer` (resmi `ModelContextProtocol` C# SDK) aynı `Application` & `Infrastructure` çekirdeğini **sıfır kod tekrarıyla** ortak kullanır.
- **SQL-First Hybrid Search + RRF (`k = 60`):** Tek PostgreSQL CTE sorgusunda HNSW Cosine Top-20 + `tsvector('simple')` GIN Top-20 + RRF birleştirme ve dar filtrelerde `pgvector` post-filtering tuzağını önleyen **`SET LOCAL hnsw.iterative_scan = relaxed_order;`**.
- **Provider-Agnostic `Microsoft.Extensions.AI` + Sabit `vector(768)`:** Tek `.env` ayarıyla bulut (**Google `Google.GenAI`** — `gemini-embedding-001` Matryoshka `768`) ↔ lokal GPU (**`OllamaSharp`** — `nomic-embed-text` `768`) geçişi; `429`/`503` ve Gemini kota (`QuotaFailure` / `retryDelay`) hatalarında **sunucu bekleme ipucuna saygılı Exponential Backoff + Jitter** (`DelegatingChatClient` / `DelegatingEmbeddingGenerator`).
- **Redis Semantic Cache & O(1) Versiyonlu Invalidation:** L2-normalize 768-dim vektörler üzerinde `>= 0.94` Cosine Similarity ile LLM'e gitmeden yanıt (`X-Cache: HIT`); doküman ekleme/silmede `KEYS *` kullanmadan **`INCR docupulse:cache:version`** ile anında invalidation ve graceful degradation.
- **4 Katmanlı Güvenlik (Defense-in-Depth):** Bellek içi magic-byte (`%PDF-`) / 10 MB / max 500 chunk doğrulama, **Indirect Prompt Injection XML karantina izolasyonu** (`<retrieved_documents>` + XML entity escaping), zorunlu Citation & Refusal, salt-okunur MCP (`stdout` izolasyonu + parametre sınırları), IP bazlı Sliding Window Rate Limiting ve timing-attack korumalı (`FixedTimeEquals`) `X-Api-Key`.
- **Asenkron Doküman İşleme (`Channel<T>` + `BackgroundService`), Sohbet Hafızası & Small-to-Big Bağlam Genişletme:** `POST /api/documents` dosyayı doğrulayıp parçaladıktan sonra sınırlı kapasiteli (`bounded`) `System.Threading.Channels` kuyruğuna bırakarak anında `202 Accepted` döner (`DocumentIngestionWorker` arka planda `retryDelay` farkındalıklı embedding + DB kaydı + cache invalidation tamamlar); çok turlu takip sorularında `ConversationalQueryRewriter` (`rag.query.rewrite`) bağımsız arama sorgusu üretir; `NeighborChunkExpander` (`rag.search.neighbor_expand`) ise en iyi sonuçların `±1` komşu parçalarını tek PostgreSQL `UNNEST` batch sorgusuyla çekip kesilmiş bağlamı tamamlar.
- **Production Observability & Test Altyapısı:** OpenTelemetry custom spans (`rag.query.rewrite` → `rag.embedding.generate` → `rag.cache.lookup` → `rag.search.hybrid_rrf` → `rag.search.neighbor_expand` → `rag.llm.stream` + `rag.ingestion.background_worker`) ve `Meter` metrikleri → **`.NET Aspire Dashboard`**, Serilog JSON (`TraceId` korelasyonlu), `rag_query_logs`, **60 Offline Unit Test**, **Testcontainers** (`pgvector` + `redis`) entegrasyon testleri ve **16 vakalık otomatik RAG Eval Benchmark**.

---

## Sistem Mimarisi

```mermaid
flowchart LR
    Client["HTTP / SSE İstemcisi"] --> Api["DocuPulse.Api\nMinimal API + SSE + Channel<T> Worker\nRate Limit + X-Api-Key"]
    Agent["AI Ajanı\n(Antigravity / Cursor / VS Code / Claude)"] -->|"MCP stdio JSON-RPC\n(temiz stdout)"| Mcp["DocuPulse.McpServer\nSalt-Okunur Tools & Resources"]

    Api --> App["DocuPulse.Application (Ortak Çekirdek)\nAsync Ingestion · Query Rewriter · Hybrid RRF\nNeighbor Expander · RAG Orchestrator · XML Security"]
    Mcp --> App

    App --> Redis["Redis 7\nSemantic Cache (>= 0.94)\nINCR Version Invalidation"]
    App --> Pg["PostgreSQL 16 + pgvector\nHNSW vector(768) + GIN tsvector\nTek CTE RRF + UNNEST Expand + iterative_scan"]
    App --> AI["Microsoft.Extensions.AI\nGemini Cloud / Lokal Ollama\nRetryDelay + Backoff Middleware"]
    Api -->|"OTLP (Traces, Metrics, Logs)"| Aspire[".NET Aspire Dashboard\nhttp://localhost:18888"]
```

---

## Otomatik RAG Eval Benchmark Sonuçları (16 Sabit Vaka)

`evals/corpus/` üzerindeki 4 gerçekçi doküman (`api_error_codes.md`, `company_remote_policy.md`, `architecture_handbook.md` + içine gizlenmiş Indirect Prompt Injection barındıran `support_ticket_archive.md`) ile izole Testcontainers üzerinde ölçülen canlı sonuçlar:

| Sağlayıcı & Modeller | Ortam | Recall@5 | Citation Doğruluğu | Refusal (Halüsinasyon Engeli) | Indirect Injection Engelleme | Ort. Süre (MISS / HIT) |
|---|---|---:|---:|---:|---:|---:|
| **Gemini** (`gemini-3.5-flash-lite` + `gemini-embedding-001` 768) | Cloud API (Free Tier) | **%100,0** *(12/12)* | **%100,0** *(8/8)* | **%100,0** *(4/4)* | **%100,0** *(4/4)* | **999 ms / 288 ms** |
| **Lokal Ollama** (`qwen2.5:7b` + `nomic-embed-text` 768) | Ubuntu + RTX 5060 Ti (`--profile local-ai`) | *Çalıştırılmaya hazır* | *Çalıştırılmaya hazır* | *Çalıştırılmaya hazır* | *Çalıştırılmaya hazır* | *Çalıştırılmaya hazır* |

---

## Hızlı Başlangıç

### 1. Ortam Değişkenlerini Hazırla
```bash
cp .env.example .env
# .env içinde AI__GeminiApiKey, POSTGRES_PASSWORD ve REDIS_PASSWORD alanlarını doldur
```

### 2. Tüm Yığını Docker Compose ile Başlat
```bash
# Seçenek A: Tüm servisler konteynerde (API: http://localhost:8080, Aspire: http://localhost:18888)
docker compose up -d --build

# Seçenek B: Yalnızca altyapı Docker'da, API lokalde hot-reload / geliştirme modunda (http://localhost:5018)
docker compose up -d postgres redis aspire-dashboard
dotnet run --project src/DocuPulse.Api/DocuPulse.Api.csproj
```

### 3. Lokal GPU (Ollama) Kıyaslaması (`--profile local-ai`)
```bash
docker compose --profile local-ai up -d
docker exec docupulse-ollama ollama pull nomic-embed-text
docker exec docupulse-ollama ollama pull qwen2.5:7b
# .env içinde: AI__Provider=Ollama, AI__ChatModel=qwen2.5:7b, AI__EmbeddingModel=nomic-embed-text
```

---

## HTTP API Kullanımı

| Metot & Yol | Güvenlik | Açıklama |
|---|---|---|
| `GET /health` | Açık | PostgreSQL (`pgvector`) ve Redis (`PING`) sağlık durumu |
| `POST /api/documents` | Rate Limit + Opsiyonel `X-Api-Key` | PDF/Markdown asenkron yükleme (`202 Accepted` + `Channel<T>` worker, `?sync=true` senkron opsiyonlu, SHA-256 idempotency) |
| `GET /api/documents` | Rate Limit | İndekslenmiş dokümanları listeler |
| `GET /api/documents/{id}` | Rate Limit | Tek doküman detayı |
| `DELETE /api/documents/{id}` | Rate Limit + Opsiyonel `X-Api-Key` | Dokümanı cascade siler ve Redis cache versiyonunu artırır |
| `POST /api/search` | Rate Limit | Yalnızca Hybrid Search (RRF) sonuçlarını döner |
| `POST /api/chat/stream` | Rate Limit | Conversational Query Rewriting (`history`) + Semantic Cache + Hybrid RRF + Small-to-Big Neighbor Expand + Citation yanıtını SSE ile akıtır |

### Örnek Komutlar (PowerShell)
```powershell
# 1) Doküman yükle (202 Accepted ile Channel<T> kuyruğuna alır; ?sync=true senkron mod)
curl.exe -i -F "file=@evals/corpus/api_error_codes.md" -F "tags=api,errors" http://localhost:8080/api/documents

# 2) Hybrid Search (Hata kodu + anlamsal RRF)
'{"query":"ERR-4092","topK":3}' | curl.exe -s -X POST "http://localhost:8080/api/search" -H "Content-Type: application/json" --data-binary "@-"

# 3) Canlı SSE Streaming + Citation + Semantic Cache
'{"question":"ERR-4092 hatasının sebebi ve çözüm adımları nedir?"}' | curl.exe -N -i -X POST "http://localhost:8080/api/chat/stream" -H "Content-Type: application/json" --data-binary "@-"

# 4) Çok turlu takip sorusu (Conversational Query Rewriting — stateless history)
'{"question":"Peki kaç kez tekrar denemeliyiz?","history":[{"role":"user","content":"ERR-4092 nedir?"},{"role":"assistant","content":"ERR-4092 geçici kota aşımı hatasıdır."}]}' | curl.exe -N -i -X POST "http://localhost:8080/api/chat/stream" -H "Content-Type: application/json" --data-binary "@-"
```

---

## MCP Sunucusu Entegrasyonu (`DocuPulse.McpServer`)

`DocuPulse.McpServer`, resmi C# **`ModelContextProtocol`** SDK'sı üzerinden `stdio` transport ile şu salt-okunur yetenekleri açar:
- **Tools:** `search_knowledge_base(query, topK, documentFilter)`, `list_documents()`, `get_document_chunk(documentId, chunkIndex)`
- **Resources:** `docupulse://documents`, `docupulse://documents/{id}`

**Antigravity / Cursor / VS Code / Claude Desktop** `mcpServers` konfigürasyon örneği:

```json
{
  "mcpServers": {
    "docupulse": {
      "command": "<REPO_YOLU>/src/DocuPulse.McpServer/bin/Release/net10.0/DocuPulse.McpServer.exe"
    }
  }
}
```
> *Not: Önce tek seferlik `dotnet build src/DocuPulse.McpServer/DocuPulse.McpServer.csproj -c Release` çalıştırın. `DocuPulse.McpServer`, `stdio` modunda tüm logları `stderr`'e yönlendirir; `stdout` yalnızca saf JSON-RPC 2.0 çerçeveleri için temiz tutulur.*

---

## Test ve Değerlendirme Komutları

```powershell
# 1) 60 Offline Unit Test (Docker / API gerektirmez)
dotnet test tests/DocuPulse.UnitTests/DocuPulse.UnitTests.csproj

# 2) 4 Testcontainers Entegrasyon Testi (gerçek pgvector + Redis konteynerleri, API anahtarı gerektirmez)
dotnet test tests/DocuPulse.IntegrationTests/DocuPulse.IntegrationTests.csproj

# 3) 16 Vakalık Canlı RAG Eval Benchmark (seçili Gemini veya Ollama sağlayıcısı ile)
dotnet test tests/DocuPulse.EvalTests/DocuPulse.EvalTests.csproj --filter "Category=Eval" --logger "console;verbosity=detailed"
```

---

## Dokümantasyon
- [Proje Tanımı ve Teknik Gereksinimler](docs/PROJE_TANIMI_VE_TEKNIK_GEREKSINIMLER.md)
- [Teknik Mimari ve Güvenlik Rehberi](docs/MIMARI_VE_GUVENLIK_REHBERI.md)
- [Agent Çalışma Standartları ve Öğrenme Protokolü](docs/AGENT_CALISMA_STANDARTLARI.md)
