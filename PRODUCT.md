# Product

<!-- impeccable:product-schema 1 -->

## Platform

web

## Stack

Plain static HTML, CSS, and vanilla JavaScript served directly from ASP.NET Core `src/DocuPulse.Api/wwwroot/` (zero Node.js, npm, or frontend build pipeline; keeps `.NET 10` repository and non-root Docker image lean).

## Users

- **Primary user:** A developer and learner building and using DocuPulse daily on their own Windows/Ubuntu machine to upload personal technical notes, PDFs, and Markdown documents, and ask grounded questions over them in Turkish or English.
- **Secondary scene:** Live walkthroughs during backend/AI systems engineering interviews when inspecting technical details on demand.

## Product Purpose

DocuPulse is a local-first enterprise knowledge engine powered by `.NET 10`, PostgreSQL `pgvector` + Full-Text Search (Hybrid Search + RRF), Redis Semantic Cache, and an official C# MCP Server. The web interface exists to make day-to-day document management and grounded Q&A effortless without terminal commands (`curl`), while keeping the underlying hybrid retrieval, citations, refusal guardrails, and observability accessible on demand rather than crowding the primary workspace.

## Positioning

Unlike generic AI chat boxes that hallucinate or require cloud SaaS lock-in, every answer in DocuPulse is strictly grounded in the user's uploaded PDF and Markdown library with mandatory file/page/section citations, automatic refusal when evidence is absent, and shared live state with external AI coding assistants (Antigravity, Cursor, Claude Desktop, VS Code) over read-only MCP.

## Operating Context

- Runs locally via `DocuPulse.Api` (`http://localhost:5018`) or Docker Compose (`http://localhost:8080`) backed by PostgreSQL 16 + `pgvector`, Redis 7, and `.NET Aspire Dashboard` (`http://localhost:18888`).
- Documents uploaded or deleted in the web UI immediately update the shared PostgreSQL index and increment the Redis cache version (`docupulse:cache:version`), keeping both the web chat and the MCP server in sync.
- Typical daily workflow: drop in a PDF or `.md` file, ask natural questions in Turkish/English, verify the exact source citation, and optionally narrow scope to a specific document or tag. Technical diagnostics (Cosine/FTS/RRF breakdown, Cache HIT/MISS, token counts, Trace ID, Aspire link, optional `X-Api-Key`) remain secondary and tucked behind progressive disclosure.

## Capabilities and Constraints

- **Document management:** `POST /api/documents` (PDF/Markdown, max 10 MB, SHA-256 + embedding model idempotency), `GET /api/documents`, `DELETE /api/documents/{id}`.
- **Grounded streaming chat:** `POST /api/chat/stream` over Server-Sent Events (`event: token`, `citations`, `done`, `error`) with cancellation support, mandatory citations, refusal detection, and Redis semantic cache.
- **Hybrid search diagnostics:** `POST /api/search` returning ranked chunks with Cosine similarity, FTS rank, and RRF score.
- **Health & optional write auth:** `GET /health` (PostgreSQL + Redis), optional `X-Api-Key` header for write/delete endpoints, Sliding Window rate limiting.
- **Hard constraints:** Must remain zero-dependency static assets inside `src/DocuPulse.Api/wwwroot/`; never fabricate backend capabilities, benchmarks, or metrics; strictly escape untrusted document/LLM output to prevent XSS; Turkish primary UI copy.

## Evidence on Hand

- Live backend endpoints in `src/DocuPulse.Api/Endpoints/` (`DocumentEndpoints.cs`, `ChatStreamEndpoints.cs`, `SearchEndpoints.cs`) and `Observability/HealthChecks.cs`.
- Indexed local project documentation (`docs/*.md`) and evaluation corpus (`evals/corpus/*.md`).

## Product Principles

1. **Calm daily reading and asking first:** Uploading a file and asking a question should feel immediate, uncluttered, and quiet—never like a cluttered telemetry dashboard.
2. **Evidence over noise:** Grounded answers and clickable/readable citations lead; raw RRF/Cosine/FTS scores, token counts, and Trace IDs reveal only when the user opens technical details.
3. **Honest boundaries:** Clearly distinguish cited answers, semantic cache hits, duplicate SHA-256 uploads, and evidence-absent refusals without technical jargon.
4. **Shared single source of truth:** Make it obvious that documents managed here live in the same PostgreSQL knowledge base served to MCP clients.
