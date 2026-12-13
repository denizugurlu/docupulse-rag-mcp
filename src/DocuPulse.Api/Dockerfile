# ==============================================================================
# Stage 1: Build & Publish (.NET 10 SDK)
# ==============================================================================
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

# Önce yalnızca .csproj dosyalarını kopyala (Docker katman önbelleği için)
COPY src/DocuPulse.Domain/DocuPulse.Domain.csproj src/DocuPulse.Domain/
COPY src/DocuPulse.Application/DocuPulse.Application.csproj src/DocuPulse.Application/
COPY src/DocuPulse.Infrastructure/DocuPulse.Infrastructure.csproj src/DocuPulse.Infrastructure/
COPY src/DocuPulse.Api/DocuPulse.Api.csproj src/DocuPulse.Api/

RUN dotnet restore src/DocuPulse.Api/DocuPulse.Api.csproj

# Kaynak kodları kopyala ve Release olarak yayınla
COPY src/ src/
RUN dotnet publish src/DocuPulse.Api/DocuPulse.Api.csproj \
    -c Release \
    -o /app/publish \
    --no-restore

# ==============================================================================
# Stage 2: Runtime (Non-Root Debian .NET 10 — Türkçe ICU & tzdata uyumlu)
# ==============================================================================
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS final
WORKDIR /app

# Türkçe kültür (ICU) ve İstanbul saat dilimi desteği
ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false \
    TZ=Europe/Istanbul

COPY --from=build /app/publish .

# Güvenlik: konteyner root yerine yerleşik non-root APP_UID (app) kullanıcısıyla çalışır
USER $APP_UID

EXPOSE 8080

ENTRYPOINT ["dotnet", "DocuPulse.Api.dll"]
