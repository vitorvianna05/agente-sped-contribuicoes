using System.Net;
using Api.Agente.A2a;
using Api.Agente.Analise;
using Api.Agente.Contracts;
using Api.Agente.Infrastructure;
using Api.Agente.Infrastructure.Consumption;
using Api.Agente.Infrastructure.OpenApi;
using Api.Agente.Infrastructure.Persistence;
using Api.Agente.Infrastructure.Security;
using Api.Agente.Llm;
using Api.Agente.Mcp;
using Api.Agente.Pesquisa;
using Api.Agente.Validacao;
using Api.Agente.Validacao.Regras;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;

namespace Api.Agente;

/// <summary>Host da API de análise SPED com validação estrutural, MCP e parecer condicionado aos gates.</summary>
public sealed partial class Program
{
    private Program() { }

    /// <summary>Inicializa a aplicação com configuração externa validada.</summary>
    /// <param name="args">Argumentos do host.</param>
    public static async Task Main(string[] args)
    {
        var migrate = args.Contains("--migrate-agent", StringComparer.Ordinal);
        var purge = args.Contains("--purge-agent", StringComparer.Ordinal);
        if (migrate && purge) { throw new AnalysisException("MAINTENANCE_MODE_AMBIGUOUS"); }
        var builder = WebApplication.CreateBuilder(args.Where(argument => argument is not ("--migrate-agent" or "--purge-agent")).ToArray());
        if (purge)
        {
            await AgentRetentionRunner.RunAsync(builder.Configuration.GetSection("AgentData").Get<AgentDataOptions>() ?? new(), TimeProvider.System, CancellationToken.None);
            return;
        }
        if (migrate)
        {
            await AgentMigrationRunner.RunAsync(builder.Configuration.GetSection("AgentData").Get<AgentDataOptions>() ?? new(), CancellationToken.None);
            return;
        }
        builder.Services.AddOptions<LlmOptions>().BindConfiguration("Llm").ValidateOnStart();
        builder.Services.AddOptions<AgentDataOptions>().BindConfiguration("AgentData").ValidateOnStart();
        builder.Services.AddOptions<LayoutPolicyOptions>().BindConfiguration("LayoutPolicy").ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<LlmOptions>, AnalysisOptionsValidator>();
        builder.Services.AddSingleton<IValidateOptions<AgentDataOptions>, AnalysisOptionsValidator>();
        builder.Services.AddSingleton<IValidateOptions<LayoutPolicyOptions>, AnalysisOptionsValidator>();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddScoped<IAnalysisLedger, PostgresAnalysisLedger>();
        builder.Services.AddScoped<IGeradorLlm, OpenAiGeradorLlm>();
        builder.Services.AddScoped<MeasuredLlm>();
        builder.Services.AddOptions<ValidacaoOptions>().BindConfiguration("Validacao").ValidateOnStart();
        builder.Services.AddOptions<PesquisaOptions>().BindConfiguration("Pesquisa").ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<ValidacaoOptions>, AnalysisOptionsValidator>();
        builder.Services.AddSingleton<IValidateOptions<PesquisaOptions>, AnalysisOptionsValidator>();
        builder.Services.AddOptions<ExplicacaoErroOptions>().BindConfiguration("ExplicacaoErro").ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<ExplicacaoErroOptions>, AnalysisOptionsValidator>();
        builder.Services.AddScoped<ExplicadorErros>();
        foreach (var regra in CatalogoRegras.Todas()) { builder.Services.AddSingleton(regra); }
        builder.Services.AddSingleton<MotorDeRegras>();
        builder.Services.AddScoped<AnaliseArquivoService>();
        builder.Services.AddScoped<PesquisaService>();
        builder.Services.AddHttpClient("OpenAIGerador", client => client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
        builder.Services.AddOptions<AgenteOptions>().Bind(builder.Configuration).ValidateOnStart();
        builder.Services.AddOptions<ConhecimentoMcpOptions>().BindConfiguration("KnowledgeMcp").ValidateOnStart();
        builder.Services.AddOptions<SpedParserOptions>().BindConfiguration("SpedParser").ValidateOnStart();
        builder.Services.AddSingleton<AgenteOptionsValidator>();
        builder.Services.AddSingleton<IValidateOptions<AgenteOptions>>(provider => provider.GetRequiredService<AgenteOptionsValidator>());
        builder.Services.AddSingleton<IValidateOptions<ConhecimentoMcpOptions>>(provider => provider.GetRequiredService<AgenteOptionsValidator>());
        builder.Services.AddSingleton<IValidateOptions<SpedParserOptions>>(provider => provider.GetRequiredService<AgenteOptionsValidator>());
        builder.Services.AddScoped<ISpedParser, SpedParser>();
        builder.Services.AddAnalysisAuthorization(builder.Configuration, builder.Environment);
        builder.Services.AddSofiaA2a();
        builder.Services.AddControllers();
        // Borda HTTP lida das opções validadas (appsettings, variáveis de ambiente ou testes), não do builder.
        builder.Services.AddCors();
        builder.Services.AddOptions<CorsOptions>().Configure<IOptions<AgenteOptions>>((cors, edge) =>
            // Somente navegadores das origens pactuadas; sem credenciais de cookie. Lista vazia = nenhuma origem.
            cors.AddPolicy(AgentCorsOptions.Policy, policy => policy
                .WithOrigins(edge.Value.Cors.AllowedOrigins).WithMethods("GET", "POST")
                .WithHeaders("Authorization", "Content-Type").WithExposedHeaders("X-Correlation-Id")));
        builder.Services.AddOptions<ForwardedHeadersOptions>().Configure<IOptions<AgenteOptions>>((forwarded, edge) =>
        {
            // TLS terminado em proxy confiável: X-Forwarded-Proto/For só dos IPs/redes configurados; sem lista, ignorados.
            var transport = edge.Value.Transport;
            forwarded.KnownProxies.Clear();
            forwarded.KnownIPNetworks.Clear();
            forwarded.ForwardLimit = 1;
            forwarded.ForwardedHeaders = transport.TrustsForwardedHeaders ? ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto : ForwardedHeaders.None;
            // Valores inválidos são recusados no startup por AgenteOptionsValidator.
            foreach (var proxy in transport.TrustedProxies)
            { if (IPAddress.TryParse(proxy, out var address)) { forwarded.KnownProxies.Add(address); } }
            foreach (var network in transport.TrustedNetworks)
            { if (System.Net.IPNetwork.TryParse(network, out var range) && range.PrefixLength > 0) { forwarded.KnownIPNetworks.Add(range); } }
        });
        if (builder.Environment.IsDevelopment())
        {
            builder.Services.AddAgentOpenApi();
        }
        builder.Services.AddTransient<BoundedKnowledgeHandler>();
        builder.Services.AddHttpClient("KnowledgeMcp", client => client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
            .AddHttpMessageHandler<BoundedKnowledgeHandler>();
        builder.Services.AddScoped<IConhecimentoClient, ConhecimentoMcpClient>();
        var app = builder.Build();
        app.UseForwardedHeaders();
        app.Use(async (context, next) =>
        {
            var options = context.RequestServices.GetRequiredService<IOptions<AgenteOptions>>().Value;
            context.TraceIdentifier = Guid.NewGuid().ToString("N");
            context.Items["ExecutionId"] = Guid.NewGuid();
            context.Response.Headers["X-Correlation-Id"] = context.TraceIdentifier;
            // Cabeçalhos CORS dependem da origem: caches/proxies não podem reutilizar a resposta entre origens.
            context.Response.OnStarting(() =>
            {
                if (!context.Response.Headers.Vary.Any(value => value?.Contains("Origin", StringComparison.OrdinalIgnoreCase) == true))
                { context.Response.Headers.Append("Vary", "Origin"); }
                return Task.CompletedTask;
            });
            var requestToken = context.RequestAborted;
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(requestToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(options.Limits.TimeoutSeconds));
            context.RequestAborted = deadline.Token;
            try
            {
                if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } feature)
                {
                    feature.MaxRequestBodySize = options.Limits.MaxRequestBytes;
                }
                if (context.Request.ContentLength > options.Limits.MaxRequestBytes)
                {
                    await Problem(context, 413, "REQUEST_TOO_LARGE");
                    return;
                }
                var ip = context.Connection.RemoteIpAddress;
                var testLoopback = app.Environment.IsEnvironment("Testing") && ip is not null &&
                    IPAddress.IsLoopback(ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip);
                if (!context.Request.IsHttps && !testLoopback)
                {
                    // Sem HTTPS efetivo o X-Forwarded-Proto não foi aplicado: o remetente é o próprio proxy, não o cliente.
                    TransportNotHttps(app.Logger, ip?.ToString() ?? "unknown", context.Request.Headers.ContainsKey("X-Forwarded-Proto"));
                    await Problem(context, 403, "TRANSPORT_DENIED");
                    return;
                }
                if (!options.Authentication.AllowedHosts.Contains(context.Request.Host.Host, StringComparer.OrdinalIgnoreCase))
                {
                    TransportHostRejected(app.Logger, context.Request.Host.Host);
                    await Problem(context, 403, "TRANSPORT_DENIED");
                    return;
                }
                await next(context);
            }
            catch (OperationCanceledException) when (requestToken.IsCancellationRequested) { throw; }
            catch (OperationCanceledException) { await Problem(context, 504, "OPERATION_TIMEOUT"); }
            catch (BadHttpRequestException exception) when (exception.StatusCode == 413)
            {
                await Problem(context, 413, "REQUEST_TOO_LARGE");
            }
            catch (AnalysisException exception)
            {
                await Problem(context, exception.Code == "EXECUTION_NOT_FOUND" ? 404 : exception.Code == "ENCODING_NOT_SUPPORTED" ? 415 : 503, exception.Code);
            }
            catch (SpedReadException exception)
            {
                var status = exception.Code switch
                {
                    "SPED_ENCODING_NOT_SUPPORTED" => 415,
                    "PARSER_NOT_CONFIGURED" => 503,
                    "SPED_FILE_EMPTY" => 422,
                    _ => 413
                };
                await Problem(context, status, exception.Code, exception.LineNumber);
            }
            catch (KnowledgeClientException exception) { await Problem(context, exception.Code == "KNOWLEDGE_TIMEOUT" ? 504 : 503, exception.Code); }
            catch (Exception exception) when (exception is not OutOfMemoryException) { await Problem(context, 503, "DEPENDENCY_UNAVAILABLE"); }
            finally
            {
                context.RequestAborted = requestToken;
                RequestCompleted(app.Logger, context.User.FindFirst("sub")?.Value ?? "anonymous", context.TraceIdentifier, context.Response.StatusCode);
            }
        });
        app.UseStatusCodePages(async status => await Problem(status.HttpContext, status.HttpContext.Response.StatusCode,
            status.HttpContext.Response.StatusCode == 401 ? "AUTHENTICATION_REQUIRED" : "REQUEST_REJECTED"));
        app.UseCors();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseSofiaA2aGuard();
        if (app.Environment.IsDevelopment()) { app.UseAgentSwagger(); }
        // CORS só nas rotas da API; health e Swagger não recebem permissão de origem.
        app.MapControllers().RequireCors(AgentCorsOptions.Policy);
        // A2A é servidor-servidor (SOFIA backend): sem CORS.
        app.MapSofiaA2a();
        app.MapGet("/health/live", () => Results.Ok(new { status = "alive", analysisAvailable = false })).AllowAnonymous();
        await app.RunAsync();
    }

    private static async Task Problem(HttpContext context, int status, string code, int? lineNumber = null)
    {
        var extensions = new Dictionary<string, object?>
        {
            ["contractVersion"] = "1.1",
            ["correlationId"] = context.TraceIdentifier,
            ["code"] = code,
            ["executionId"] = context.Items["ExecutionId"],
            ["lineNumber"] = lineNumber
        };
        if (status is not (401 or 403) && await ExplainAsync(context, status, code, lineNumber) is { } explanation)
        { extensions["errorExplanation"] = explanation; }
        await Results.Problem(statusCode: status, title: code, extensions: extensions).ExecuteAsync(context);
    }

    /// <summary>
    /// Explicação estruturada (ADR 0006) só para chamadores autenticados; IA apenas com o escopo da rota (consumo auditado na execução),
    /// caso contrário o catálogo determinístico. Nunca falha a resposta de erro original.
    /// </summary>
    private static async Task<ErrorExplanation?> ExplainAsync(HttpContext context, int status, string code, int? lineNumber)
    {
        try
        {
            var user = context.User;
            if (user.Identity?.IsAuthenticated != true)
            {
                // 413 pelo Content-Length ocorre antes do pipeline de autenticação.
                var authenticated = await context.AuthenticateAsync();
                if (!authenticated.Succeeded) { return null; }
                user = authenticated.Principal;
            }
            var subject = user.FindFirst("sub")?.Value;
            if (string.IsNullOrWhiteSpace(subject)) { return null; }
            var path = context.Request.Path;
            var (operation, scope) = path.StartsWithSegments("/api/v1/analises") ? (OperationTypes.Analise, "analysis.execute")
                : path.StartsWithSegments("/api/v1/pesquisas") ? (OperationTypes.Pesquisa, "analysis.search") : (null, null);
            var scopes = user.FindAll("scope").Concat(user.FindAll("scp")).SelectMany(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries));
            var permitted = operation is not null && scopes.Contains(scope, StringComparer.Ordinal);
            var identity = new ExecutionIdentity((Guid)context.Items["ExecutionId"]!, context.TraceIdentifier, subject, user.FindFirst("organization_id")?.Value);
            var limits = context.RequestServices.GetRequiredService<IOptions<AgenteOptions>>().Value.Limits;
            using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(limits.TimeoutSeconds));
            return await context.RequestServices.GetRequiredService<ExplicadorErros>().ExplicarAsync(identity, operation ?? OperationTypes.Analise,
                $"http_{status}", code, [], lineNumber, permitted, permitted, deadline.Token);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException) { return CatalogoErros.Explicar(code); }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Agent request actor={Actor} correlation={Correlation} status={Status}")]
    private static partial void RequestCompleted(ILogger logger, string actor, string correlation, int status);

    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Transport rejected: request is not HTTPS; sender {RemoteIp} (X-Forwarded-Proto present: {HasForwardedProto}). If this is the platform proxy, add it to Transport:TrustedProxies or Transport:TrustedNetworks")]
    private static partial void TransportNotHttps(ILogger logger, string remoteIp, bool hasForwardedProto);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Transport rejected: host {Host} is not in Authentication:AllowedHosts")]
    private static partial void TransportHostRejected(ILogger logger, string host);
}
