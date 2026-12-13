# Sistem Mimarisi ve SLA Rehberi

## Erişilebilirlik ve Performans Hedefleri (SLA)
Üretim API servislerinin aylık erişilebilirlik (uptime) hedefi %99.95 olarak belirlenmiştir. Önbellek isabeti (Cache HIT) olan sorgularda P95 yanıt süresi 250 milisaniyenin altında olmalıdır.

## Felaket Kurtarma (RPO ve RTO)
PostgreSQL ana veritabanı her 15 dakikada bir artımlı yedeklenir; dolayısıyla maksimum veri kaybı hedefi (RPO) 15 dakikadır. Tam sistem geri yükleme süresi hedefi (RTO) en fazla 1 saattir.

## Veri ve Arama Altyapısı
Anlamsal vektör araması için PostgreSQL pgvector üzerinde 768 boyutlu HNSW indeksi (m=16, ef_construction=64), tam metin araması için ise GIN indeksli tsvector kullanılır. İki kanal k=60 sabitli Reciprocal Rank Fusion (RRF) ile birleştirilir.
