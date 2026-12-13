# DocuPulse Ödeme ve Entegrasyon API Hata Kodları

## ERR-4092 — Ödeme Sağlayıcı Kota Aşımı
- **HTTP Durum Kodu:** 429 Too Many Requests
- **Sebep:** Ödeme sağlayıcısının dakikalık istek limiti aşıldı.
- **Çözüm:** İstemci Exponential Backoff + Jitter stratejisiyle en fazla 3 kez tekrar denemelidir (1 saniye, 2 saniye, 4 saniye). 3 deneme sonunda hâlâ başarısızsa işlem kuyruğa alınmalıdır.

## ERR-5104 — Veritabanı Bağlantı Havuzu Dolu
- **HTTP Durum Kodu:** 503 Service Unavailable
- **Sebep:** PostgreSQL Npgsql bağlantı havuzundaki maksimum 100 bağlantı eş zamanlı olarak doldu.
- **Çözüm:** Uzun süren okuma sorguları kontrol edilmeli, `statement_timeout` 5 saniye ile sınırlandırılmalı ve otomatik sağlık kontrolü `/health` üzerinden izlenmelidir.

## ERR-2018 — Geçersiz Webhook İmzası
- **HTTP Durum Kodu:** 401 Unauthorized
- **Sebep:** Gelen webhook isteğindeki `X-Webhook-Signature` HMAC-SHA256 imzası beklenen anahtarla eşleşmiyor.
- **Çözüm:** Paylaşılan webhook sırrı yenilenmeli ve karşılaştırma mutlaka sabit zamanlı (`FixedTimeEquals`) yapılmalıdır.

## ERR-6301 — Doküman Parça Limiti Aşıldı
- **HTTP Durum Kodu:** 400 Bad Request
- **Sebep:** Yüklenen PDF veya Markdown dosyası izin verilen maksimum 500 chunk sınırını aştı.
- **Çözüm:** Doküman mantıksal bölümlere ayrılarak birden fazla dosya hâlinde yüklenmelidir.
