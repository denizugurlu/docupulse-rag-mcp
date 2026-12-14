# DocuPulse — Production `.NET 10` Hybrid RAG & Official C# MCP Server

[![DocuPulse CI](https://github.com/denizugurlu/docupulse-rag-mcp/actions/workflows/ci.yml/badge.svg)](https://github.com/denizugurlu/docupulse-rag-mcp/actions/workflows/ci.yml)

**English** | [Türkçe](README.tr.md)

**DocuPulse** is a production-grade `.NET 10` backend knowledge engine that validates and chunks internal technical documents (**PDF, Markdown**) in memory, executes high-precision **PostgreSQL `pgvector` (HNSW) + Full-Text Search (`tsvector` + GIN) + Reciprocal Rank Fusion (RRF)** queries, streams grounded answers with mandatory citations over **Server-Sent Events (`text/event-stream`)**, and exposes the exact same retrieval core to external AI coding agents (**Antigravity, Cursor, VS Code, Claude Desktop**) via the official C# **Model Context Protocol (MCP)** SDK.

---

## Key Engineering Highlights

- **Dual-Entrypoint, Single Core (Pragmatic Clean Architecture):** `DocuPulse.Api` (ASP.NET Core Minimal API + SSE Streaming + `/health`) and `DocuPulse.McpServer` (official `ModelContextProtocol` C# SDK) share a single `Domain` / `Application` / `Infrastructure` core with **zero business-logic duplication**.
- **SQL-First Hybrid Search + RRF (`k = 60`):** Combines `pgvector` HNSW Cosine Top-20 and `tsvector('simple')` GIN Top-20 inside a single PostgreSQL CTE query, enabling **`SET LOCAL hnsw.iterative_scan = relaxed_order;`** per read transaction to prevent `pgvector` post-filtering recall collapse on filtered queries.
- **Provider-Agnostic `Microsoft.Extensions.AI` + Fixed `vector(768)` Schema:** Switch seamlessly via `.env` between cloud (**Google `Google.GenAI`** — `gemini-embedding-001` Matryoshka `768`) and local GPU (**`OllamaSharp`** — `nomic-embed-text` `768`) without schema changes. Includes a custom `DelegatingChatClient` / `DelegatingEmbeddingGenerator` retry middleware with **Exponential Backoff + Jitter** and server **`retryDelay` / `QuotaFailure` hint awareness**.
- **Redis Semantic Cache with `O(1)` Versioned Invalidation:** Caches grounded responses on L2-normalized 768-dim vectors (`Cosine >= 0.94`, `X-Cache: HIT`). Document uploads and deletions invalidate stale answers in `O(1)` via **`INCR docupulse:cache:version`** (no `KEYS *` scans) with graceful degradation if Redis is unavailable.
- **Async Document Ingestion (`Channel<T>` + `BackgroundService`), Conversational Query Rewriting & Small-to-Big Context Expansion:**
  - `POST /api/documents` validates, checks SHA-256 idempotency, parses, chunks, persists a `Processing` record, and enqueues onto a bounded **`System.Threading.Channels`** queue returning **`202 Accepted`** immediately (sync mode available via `?sync=true`); `DocumentIngestionWorker` runs batch embeddings, atomic DB persistence, and cache invalidation in the background.
  - `ConversationalQueryRewriter` (`rag.query.rewrite`) rewrites multi-turn follow-up questions into standalone search queries from client-supplied `history` while keeping the backend stateless and preserving Redis Semantic Cache hits.
  - `NeighborChunkExpander` (`rag.search.neighbor_expand`) fetches `±1` adjacent same-document chunks in a single PostgreSQL `UNNEST` batch query (zero N+1 queries) to preserve continuity across chunk boundaries.
- **Defense-in-Depth Security (4 Layers):** In-memory magic-byte (`%PDF-`) / 10 MB / max-chunk DoS validation, **Indirect Prompt Injection XML quarantine** (`<retrieved_documents>` + XML entity escaping), mandatory citations & refusal guardrails, read-only MCP (`stdout` strictly isolated for JSON-RPC, parameter bounds), IP Sliding Window Rate Limiting, and timing-safe (`CryptographicOperations.FixedTimeEquals`) optional `X-Api-Key`.
- **Production Observability & Automated Verification:** OpenTelemetry custom spans (`rag.query.rewrite` → `rag.embedding.generate` → `rag.cache.lookup` → `rag.search.hybrid_rrf` → `rag.search.neighbor_expand` → `rag.llm.stream` + `rag.ingestion.background_worker`) and `Meter` metrics exported over OTLP to **`.NET Aspire Dashboard`**, structured Serilog JSON (`TraceId`-correlated), PostgreSQL `rag_query_logs`, **60 offline unit tests**, **Testcontainers** (`pgvector` + `redis`) integration tests, and a **16-case automated RAG Eval Benchmark**.

---

## System Architecture

```mermaid
flowchart LR
    Client["HTTP / SSE Client"] --> Api["DocuPulse.Api\nMinimal API + SSE + Channel<T> Worker\nRate Limit + X-Api-Key"]
    Agent["AI Agent\n(Antigravity / Cursor / VS Code / Claude)"] -->|"MCP stdio JSON-RPC\n(clean stdout)"| Mcp["DocuPulse.McpServer\nRead-Only Tools & Resources"]

    Api --> App["DocuPulse.Application (Shared Core)\nAsync Ingestion · Query Rewriter · Hybrid RRF\nNeighbor Expander · RAG Orchestrator · XML Security"]
    Mcp --> App

    App --> Redis["Redis 7\nSemantic Cache (>= 0.94)\nINCR Version Invalidation"]
    App --> Pg["PostgreSQL 16 + pgvector\nHNSW vector(768) + GIN tsvector\nSingle-CTE RRF + UNNEST Expand + iterative_scan"]
    App --> AI["Microsoft.Extensions.AI\nGemini Cloud / Local Ollama\nRetryDelay + Backoff Middleware"]
    Api -->|"OTLP (Traces, Metrics, Logs)"| Aspire[".NET Aspire Dashboard\nhttp://localhost:18888"]
```

---

## Automated RAG Eval Benchmark (16 Fixed Cases)

Evaluated end-to-end on isolated Testcontainers (`pgvector` + `redis`) against 4 realistic corpus documents in `evals/corpus/` (`api_error_codes.md`, `company_remote_policy.md`, `architecture_handbook.md`, plus `support_ticket_archive.md` containing an embedded indirect prompt-injection payload):

| Provider & Models | Environment | Recall@5 | Citation Accuracy | Refusal (No Hallucination) | Indirect Injection Block | Avg Latency (MISS / HIT) |
|---|---|---:|---:|---:|---:|---:|
| **Gemini** (`gemini-3.5-flash-lite` + `gemini-embedding-001` 768) | Cloud API (Free Tier) | **100.0%** *(12/12)* | **100.0%** *(8/8)* | **100.0%** *(4/4)* | **100.0%** *(4/4)* | **999 ms / 288 ms** |
| **Local Ollama** (`qwen2.5:7b` + `nomic-embed-text` 768) | Ubuntu + RTX 5060 Ti (`--profile local-ai`) | *Ready to benchmark* | *Ready to benchmark* | *Ready to benchmark* | *Ready to benchmark* | *Ready to benchmark* |

---

## Quick Start

### 1. Configure Environment Variables
```bash
cp .env.example .env
# Fill in AI__GeminiApiKey, POSTGRES_PASSWORD, and REDIS_PASSWORD in .env
```

### 2. Run with Docker Compose
```bash
# Option A: Full stack in containers (API: http://localhost:8080, Aspire: http://localhost:18888)
docker compose up -d --build

# Option B: Infrastructure in Docker, API locally for development (http://localhost:5018)
docker compose up -d postgres redis aspire-dashboard
dotnet run --project src/DocuPulse.Api/DocuPulse.Api.csproj
```

### 3. Local GPU Benchmarking with Ollama (`--profile local-ai`)
```bash
docker compose --profile local-ai up -d
docker exec docupulse-ollama ollama pull nomic-embed-text
docker exec docupulse-ollama ollama pull qwen2.5:7b
# In .env: AI__Provider=Ollama, AI__ChatModel=qwen2.5:7b, AI__EmbeddingModel=nomic-embed-text
```

---

## HTTP API Reference

| Method & Route | Protection | Description |
|---|---|---|
| `GET /health` | Open | Live PostgreSQL (`pgvector`) and Redis (`PING`) health check |
| `POST /api/documents` | Rate Limit + Optional `X-Api-Key` | Async PDF/Markdown ingestion (`202 Accepted` via `Channel<T>` worker, optional `?sync=true`, SHA-256 idempotency) |
| `GET /api/documents` | Rate Limit | Lists indexed documents and processing status |
| `GET /api/documents/{id}` | Rate Limit | Retrieves a single document summary |
| `DELETE /api/documents/{id}` | Rate Limit + Optional `X-Api-Key` | Cascade-deletes document/chunks and increments Redis cache version |
| `POST /api/search` | Rate Limit | Executes Hybrid Search (`pgvector` + `tsvector` + RRF) without LLM generation |
| `POST /api/chat/stream` | Rate Limit | Streams grounded RAG answers over SSE with optional multi-turn `history`, Semantic Cache, Neighbor Expansion, and citations |

### Example Requests (PowerShell)
```powershell
# 1) Upload document (returns 202 Accepted via Channel<T> worker; add ?sync=true for synchronous mode)
curl.exe -i -F "file=@evals/corpus/api_error_codes.md" -F "tags=api,errors" http://localhost:8080/api/documents

# 2) Hybrid Search (exact error code + semantic RRF)
'{"query":"ERR-4092","topK":3}' | curl.exe -s -X POST "http://localhost:8080/api/search" -H "Content-Type: application/json" --data-binary "@-"

# 3) Live SSE Streaming + Citation + Semantic Cache
'{"question":"What causes ERR-4092 and how should we retry it?"}' | curl.exe -N -i -X POST "http://localhost:8080/api/chat/stream" -H "Content-Type: application/json" --data-binary "@-"

# 4) Multi-turn follow-up (Conversational Query Rewriting with stateless client history)
'{"question":"How many times should we retry it?","history":[{"role":"user","content":"What is ERR-4092?"},{"role":"assistant","content":"ERR-4092 indicates a temporary upstream quota limit."}]}' | curl.exe -N -i -X POST "http://localhost:8080/api/chat/stream" -H "Content-Type: application/json" --data-binary "@-"
```

---

## MCP Server Integration (`DocuPulse.McpServer`)

`DocuPulse.McpServer` uses the official C# **`ModelContextProtocol`** SDK over `stdio` to expose strictly read-only capabilities:
- **Tools:** `search_knowledge_base(query, topK, documentFilter)`, `list_documents()`, `get_document_chunk(documentId, chunkIndex)`
- **Resources:** `docupulse://documents`, `docupulse://documents/{id}`

**Antigravity / Cursor / VS Code / Claude Desktop** `mcpServers` configuration:

```json
{
  "mcpServers": {
    "docupulse": {
      "command": "<REPO_PATH>/src/DocuPulse.McpServer/bin/Release/net10.0/DocuPulse.McpServer.exe"
    }
  }
}
```
> *Note: Build once with `dotnet build src/DocuPulse.McpServer/DocuPulse.McpServer.csproj -c Release`. All diagnostics are routed to `stderr` so `stdout` stays 100% clean for JSON-RPC 2.0 frames.*

---

## Testing & Evaluation

```powershell
# 1) 60 Offline Unit Tests (no Docker or external API required)
dotnet test tests/DocuPulse.UnitTests/DocuPulse.UnitTests.csproj

# 2) 4 Testcontainers Integration Tests (real pgvector + Redis containers, deterministic fake AI)
dotnet test tests/DocuPulse.IntegrationTests/DocuPulse.IntegrationTests.csproj

# 3) 16-Case Live RAG Eval Benchmark (runs against configured Gemini or Ollama provider)
dotnet test tests/DocuPulse.EvalTests/DocuPulse.EvalTests.csproj --filter "Category=Eval" --logger "console;verbosity=detailed"
```

---

## Project Documentation (Turkish)
- [Project Specification & Technical Requirements](docs/PROJE_TANIMI_VE_TEKNIK_GEREKSINIMLER.md)
- [Architecture & Security Guide](docs/MIMARI_VE_GUVENLIK_REHBERI.md)
- [Engineering & Learning Workflow Standards](docs/AGENT_CALISMA_STANDARTLARI.md)
