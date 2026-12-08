using System.Net;
using Api.RAG.Domain.Knowledge;
using Api.RAG.Infrastructure.Configuration;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;

namespace Api.RAG.Infrastructure.Security;

internal sealed partial class TransportGuardMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, IOptions<RagOptions> options, IHostEnvironment environment,
        ILogger<TransportGuardMiddleware> logger)
    {
        var auth = options.Value.Authentication;
        var maximum = options.Value.Processing.MaxFileBytes;
        if (context.Request.Path.StartsWithSegments("/api/v1/ingest"))
        {
            maximum = checked(maximum + 131072); // Metadados limitados a 64 KiB e overhead multipart limitado.
        }
        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } bodyLimit)
        {
            bodyLimit.MaxRequestBodySize = maximum;
        }

        if (context.Request.ContentLength > maximum)
        {
            throw new KnowledgeException("FILE_TOO_LARGE");
        }
        var host = context.Request.Host.Host;
        var synthetic = environment.IsEnvironment("Testing") &&
            options.Value.ConfigurationPurpose == "SyntheticTestsOnly_NotApprovedForProduction";
        var loopback = host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            (IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address));
        if (!auth.AllowedHosts.Contains(host, StringComparer.OrdinalIgnoreCase))
        {
            LogHostRejected(logger, host);
            throw new KnowledgeException("INVALID_ARGUMENT");
        }
        if (!context.Request.IsHttps && !(synthetic && loopback))
        {
            // Sem HTTPS efetivo: o X-Forwarded-Proto não foi aplicado, então o remetente é o próprio proxy (não o cliente).
            LogNotHttps(logger, context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                context.Request.Headers.ContainsKey("X-Forwarded-Proto"));
            throw new KnowledgeException("INVALID_ARGUMENT");
        }

        if (context.Request.Headers.TryGetValue("Origin", out var origin) &&
            (origin.Count != 1 || !auth.AllowedOrigins.Contains(origin.ToString(), StringComparer.Ordinal)))
        {
            throw new KnowledgeException("PERMISSION_DENIED");
        }

        await next(context);
    }

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Transport rejected: host {Host} is not in Authentication:AllowedHosts")]
    private static partial void LogHostRejected(ILogger logger, string host);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Transport rejected: request is not HTTPS; sender {RemoteIp} (X-Forwarded-Proto present: {HasForwardedProto}). If this is the platform proxy, add its network to Transport:TrustedNetworks")]
    private static partial void LogNotHttps(ILogger logger, string remoteIp, bool hasForwardedProto);
}
