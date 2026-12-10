-- ==============================================================================
-- DocuPulse — PostgreSQL 16 + pgvector Başlatma Betiği
-- ==============================================================================

-- 1. pgvector uzantısını etkinleştir (vector(768) tipi ve HNSW indeksi için)
CREATE EXTENSION IF NOT EXISTS vector;

-- 2. Yüklenen dokümanların metadata tablosu
CREATE TABLE IF NOT EXISTS documents (
    id              UUID         PRIMARY KEY,
    file_name       VARCHAR(255) NOT NULL,
    content_type    VARCHAR(64)  NOT NULL CHECK (content_type IN ('application/pdf', 'text/markdown')),
    file_size_bytes BIGINT       NOT NULL CHECK (file_size_bytes > 0 AND file_size_bytes <= 10485760),
    content_sha256  CHAR(64)     NOT NULL,
    page_count      INT          NOT NULL DEFAULT 1 CHECK (page_count >= 1),
    chunk_count     INT          NOT NULL DEFAULT 0 CHECK (chunk_count >= 0),
    tags            TEXT[]       NOT NULL DEFAULT '{}',
    embedding_model VARCHAR(100) NOT NULL,
    status          VARCHAR(24)  NOT NULL CHECK (status IN ('Processing', 'Ready', 'Failed')),
    created_at      TIMESTAMPTZ  NOT NULL DEFAULT NOW(),

    -- Aynı dokümanın aynı embedding modeliyle mükerrer yüklenmesini engeller;
    -- fakat Gemini ve lokal Ollama indekslerinin aynı DB'de yan yana durmasına izin verir.
    CONSTRAINT uq_documents_sha256_embedding_model UNIQUE (content_sha256, embedding_model)
);

-- 3. Parçalanmış metinler, 768-dim vektörler ve otomatik Full-Text Search sütunu
CREATE TABLE IF NOT EXISTS document_chunks (
    id              BIGSERIAL    PRIMARY KEY,
    document_id     UUID         NOT NULL REFERENCES documents(id) ON DELETE CASCADE,
    chunk_index     INT          NOT NULL CHECK (chunk_index >= 0),
    page_number     INT          NULL CHECK (page_number IS NULL OR page_number >= 1),
    section_title   VARCHAR(255) NULL,
    content         TEXT         NOT NULL,
    token_estimate  INT          NOT NULL CHECK (token_estimate > 0),
    embedding_model VARCHAR(100) NOT NULL,
    embedding       vector(768)  NOT NULL,
    search_vector   tsvector     GENERATED ALWAYS AS (
                        to_tsvector('simple', coalesce(section_title, '') || ' ' || content)
                    ) STORED,
    created_at      TIMESTAMPTZ  NOT NULL DEFAULT NOW(),

    CONSTRAINT uq_document_chunks_doc_index UNIQUE (document_id, chunk_index)
);

-- 4. API ve MCP sorgu denetim / analitik tablosu
CREATE TABLE IF NOT EXISTS rag_query_logs (
    id                    BIGSERIAL        PRIMARY KEY,
    trace_id              VARCHAR(64)      NULL,
    source_channel        VARCHAR(16)      NOT NULL CHECK (source_channel IN ('Api', 'Mcp')),
    user_query            TEXT             NOT NULL,
    document_filter       UUID             NULL,
    tag_filter            VARCHAR(64)      NULL,
    cache_hit             BOOLEAN          NOT NULL DEFAULT FALSE,
    cache_similarity      DOUBLE PRECISION NULL,
    retrieved_chunk_count INT              NOT NULL DEFAULT 0 CHECK (retrieved_chunk_count >= 0),
    top_rrf_score         DOUBLE PRECISION NULL,
    status                VARCHAR(32)      NOT NULL CHECK (status IN ('Success', 'CacheHit', 'Refused', 'Failed')),
    ai_provider           VARCHAR(32)      NOT NULL,
    chat_model            VARCHAR(64)      NULL,
    embedding_model       VARCHAR(64)      NOT NULL,
    prompt_tokens         INT              NULL,
    completion_tokens     INT              NULL,
    latency_ms            INT              NOT NULL CHECK (latency_ms >= 0),
    created_at            TIMESTAMPTZ      NOT NULL DEFAULT NOW()
);

-- ==============================================================================
-- 5. Performans ve Hybrid Search İndeksleri
-- ==============================================================================

-- Vektör araması için HNSW indeksi (Cosine mesafesi: <=> operatörü)
CREATE INDEX IF NOT EXISTS idx_document_chunks_embedding_hnsw
    ON document_chunks
    USING hnsw (embedding vector_cosine_ops)
    WITH (m = 16, ef_construction = 64);

-- Tam metin (Full-Text Search) araması için GIN indeksi
CREATE INDEX IF NOT EXISTS idx_document_chunks_search_vector_gin
    ON document_chunks
    USING gin (search_vector);

-- Doküman içi parça erişimi (MCP get_document_chunk için)
CREATE INDEX IF NOT EXISTS idx_document_chunks_doc_chunk
    ON document_chunks (document_id, chunk_index);

-- Aktif embedding modeline göre hızlı filtreleme
CREATE INDEX IF NOT EXISTS idx_document_chunks_embedding_model
    ON document_chunks (embedding_model);

-- Etiket (tags) dizisinde hızlı filtreleme
CREATE INDEX IF NOT EXISTS idx_documents_tags_gin
    ON documents
    USING gin (tags);

-- Sorgu loglarını en yeniden eskiye hızlı okuma
CREATE INDEX IF NOT EXISTS idx_rag_query_logs_created_at
    ON rag_query_logs (created_at DESC);