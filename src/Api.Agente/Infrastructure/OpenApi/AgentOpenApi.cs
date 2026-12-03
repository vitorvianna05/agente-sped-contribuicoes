using Api.Agente.Contracts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.OpenApi;

namespace Api.Agente.Infrastructure.OpenApi;

[AttributeUsage(AttributeTargets.Method)]
internal sealed class OpenApiSpedUploadAttribute : Attribute;

internal static class AgentOpenApi
{
    public static IServiceCollection AddAgentOpenApi(this IServiceCollection services) =>
        services.AddOpenApi("v1", options =>
        {
            options.AddDocumentTransformer(async (document, context, _) =>
            {
                var bearerAuthentication = await UsesBearer(context.ApplicationServices);
                document.Info = new OpenApiInfo
                {
                    Title = "Api.Agente — SPED Contribuições",
                    Version = "v1",
                    Description = "Dois endpoints: análise de arquivo (catálogo de regras + resumo opcional, sem RAG) e " +
                        "pesquisa no guia (RAG por MCP + resposta com citações). Envie o arquivo original Latin-1/CRLF pelo seletor de arquivo. " +
                        "Exige política/conexão de auditoria configuradas; nenhum resultado equivale a conformidade fiscal. " +
                        (bearerAuthentication ? "Use Authorize com o JWT da Api.Agente, não o token da RAG." :
                            "Modo local sem JWT: somente Development/loopback, com HTTPS e hosts permitidos.")
                };
                if (bearerAuthentication)
                {
                    document.Components ??= new OpenApiComponents();
                    document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
                    document.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
                    {
                        Type = SecuritySchemeType.Http,
                        Scheme = "bearer",
                        BearerFormat = "JWT",
                        Description = "JWT com subject e scope analysis.execute (análise) ou analysis.search (pesquisa); diagnóstico exige analysis.diagnose e atribuição administrativa."
                    };
                }
            });
            options.AddOperationTransformer(async (operation, context, token) =>
            {
                var metadata = context.Description.ActionDescriptor.EndpointMetadata;
                var authorized = metadata.OfType<IAuthorizeData>().Any() && !metadata.OfType<IAllowAnonymous>().Any();
                var bearerAuthentication = await UsesBearer(context.ApplicationServices);
                if (bearerAuthentication && authorized)
                {
                    operation.Security = [new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("Bearer", context.Document)] = [] }];
                }
                operation.Responses ??= new OpenApiResponses();
                if (authorized)
                {
                    var problem = await context.GetOrCreateSchemaAsync(typeof(ProblemDetails), cancellationToken: token);
                    foreach (var (status, description) in new[]
                    {
                        ("401", "Autenticação obrigatória."), ("403", "Transporte, permissão ou atribuição negados."),
                        ("413", "Limite da requisição ou do parser excedido."),
                        ("503", "Configuração, auditoria ou dependência indisponível."), ("504", "Prazo da operação excedido.")
                    })
                    {
                        operation.Responses[status] = new OpenApiResponse
                        {
                            Description = description,
                            Content = new Dictionary<string, OpenApiMediaType> { ["application/problem+json"] = new() { Schema = problem } }
                        };
                    }
                }
                if (metadata.OfType<OpenApiSpedUploadAttribute>().Any())
                {
                    operation.RequestBody = new OpenApiRequestBody
                    {
                        Required = true,
                        Description = "Arquivo SPED original ISO-8859-1 (Latin-1), com CRLF. Corpo bruto; não enviar JSON ou multipart.",
                        Content = new Dictionary<string, OpenApiMediaType>
                        {
                            ["application/octet-stream"] = BinaryFile(),
                            ["text/plain"] = BinaryFile()
                        }
                    };
                    operation.Responses["415"] = new OpenApiResponse { Description = "Tipo de conteúdo ou charset incompatível; use application/octet-stream com o arquivo original." };
                }
                switch (context.Description.RelativePath)
                {
                    case "api/v1/analises":
                        operation.Summary = "Analisar arquivo SPED pelas regras internas (sem RAG)";
                        operation.Description = "Exige analysis.execute. Catálogo efd-006-v1 com ocorrências por linha/registro/campo e resumo opcional " +
                            "(resumo=false dispensa o LLM). Status completed/partial/failed/unsupported no JSON, em HTTP 200; não é conformidade fiscal. " +
                            "failed/unsupported e ProblemDetails trazem errorExplanation (origem llm ou system).";
                        operation.Responses["200"] = new OpenApiResponse
                        {
                            Description = "Ocorrências, regras executadas e não realizadas, resumo opcional, limitações e errorExplanation em falhas (contrato 2.1).",
                            Content = new Dictionary<string, OpenApiMediaType> { ["application/json"] = new() { Schema = await context.GetOrCreateSchemaAsync(typeof(AnaliseResult), cancellationToken: token) } }
                        };
                        break;
                    case "api/v1/pesquisas":
                        operation.Summary = "Pesquisar no guia (RAG) e responder com citações";
                        operation.Description = "Exige analysis.search. Corpo JSON {pergunta, tipoDocumento?, versaoLayout?}. Sem evidência retorna no_evidence " +
                            "sem chamar o LLM; citações vêm só de trechos recuperados e resolvidos (contrato 1.1). Fora de answered há errorExplanation.";
                        operation.RequestBody = new OpenApiRequestBody
                        {
                            Required = true,
                            Content = new Dictionary<string, OpenApiMediaType> { ["application/json"] = new() { Schema = await context.GetOrCreateSchemaAsync(typeof(PesquisaRequest), cancellationToken: token) } }
                        };
                        operation.Responses["200"] = new OpenApiResponse
                        {
                            Description = "Resposta, citações, limitações e rastreio MCP.",
                            Content = new Dictionary<string, OpenApiMediaType> { ["application/json"] = new() { Schema = await context.GetOrCreateSchemaAsync(typeof(PesquisaResult), cancellationToken: token) } }
                        };
                        break;
                    case "api/v1/analises/{id}/consumo":
                    case "api/v1/pesquisas/{id}/consumo":
                        operation.Summary = "Consultar tentativas e consumo da própria execução";
                        operation.Description = "Mesmo subject/organização e mesmo tipo de execução. Custos e tokens não informados permanecem nulos.";
                        operation.Responses["404"] = new OpenApiResponse { Description = "Execução inexistente, expirada, de outro tipo ou de outro contexto." };
                        break;
                    case "admin/v1/knowledge/readiness":
                        operation.Summary = "Diagnosticar descoberta e contratos MCP";
                        operation.Description = "Exige analysis.diagnose e principal administrativo atribuído, ou modo local autorizado. Não executa análise fiscal.";
                        break;
                    case "health/live":
                        operation.Summary = "Consultar disponibilidade do processo";
                        operation.Description = "Não comprova prontidão fiscal, banco, RAG ou OpenAI.";
                        break;
                }
            });
        });

    private static async Task<bool> UsesBearer(IServiceProvider services) =>
        (await services.GetRequiredService<IAuthenticationSchemeProvider>().GetDefaultAuthenticateSchemeAsync())?.HandlerType == typeof(JwtBearerHandler);

    private static OpenApiMediaType BinaryFile() => new()
    {
        Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "binary" }
    };

    public static void UseAgentSwagger(this WebApplication app)
    {
        app.MapOpenApi("/openapi/v1.json").AllowAnonymous();
        app.UseSwaggerUI(options =>
        {
            options.RoutePrefix = "swagger";
            options.SwaggerEndpoint("../openapi/v1.json", "Api.Agente v1");
            options.DocumentTitle = "Api.Agente — Swagger";
            options.DisplayRequestDuration();
        });
    }
}
