using DocuPulse.Infrastructure;
using DocuPulse.Infrastructure.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

// 1. Proje kökündeki .env dosyasını yükle (MCP istemcisi farklı çalışma dizininden başlatsa bile bulur)
EnvFileLoader.LoadIfPresent();

HostApplicationBuilder builder = Host.CreateApplicationBuilder(args);

// 2. KRİTİK MCP STDIO KURALI: stdout YALNIZCA JSON-RPC mesajlarına aittir!
//    Hiçbir log satırı stdout'a yazılmamalı; tüm loglar (Trace dahil) yalnızca stderr'e gider.
builder.Logging.ClearProviders();
builder.Logging.AddConsole(options =>
{
    options.LogToStandardErrorThreshold = LogLevel.Trace;
});

// 3. Çift Giriş Noktalı Tek Çekirdek: DocuPulse.Api ile SIFIR kod tekrarıyla aynı servisler!
builder.Services.AddDocuPulseServices(builder.Configuration);

// 4. Resmi C# MCP SDK sunucusunu stdio transport, Tools ve Resources ile kaydet
builder.Services
    .AddMcpServer(options =>
    {
        options.ServerInfo = new()
        {
            Name = "DocuPulse",
            Version = "1.0.0"
        };
    })
    .WithStdioServerTransport()
    .WithToolsFromAssembly()
    .WithResourcesFromAssembly();

using IHost host = builder.Build();
await host.RunAsync();
