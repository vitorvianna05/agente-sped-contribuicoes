using System.Text.Json;
using Api.Agente.Analise;
using Api.Agente.Contracts;
using Api.Agente.Pesquisa;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Agente.Controllers;

/// <summary>Pesquisa de conhecimento (contrato 1.0): pergunta → RAG por MCP → resposta com citações.</summary>
[ApiController, Route("api/v1/pesquisas"), Authorize(Policy = "analysis.search")]
public sealed class PesquisasController : ControllerBase
{
    /// <summary>Responde à pergunta somente com trechos recuperados e resolvidos; sem evidência, não chama o LLM.</summary>
    /// <param name="token">Cancelamento HTTP.</param>
    /// <returns>Resposta, citações, limitações e rastreio das chamadas MCP.</returns>
    [HttpPost, Consumes("application/json")]
    public async Task<IActionResult> Search(CancellationToken token)
    {
        PesquisaRequest? pedido;
        try { pedido = await JsonSerializer.DeserializeAsync<PesquisaRequest>(Request.Body, AnalysisJson.Options, token); }
        catch (JsonException) { pedido = null; }
        Response.Headers.CacheControl = "no-store";
        var resultado = await HttpContext.RequestServices.GetRequiredService<PesquisaService>()
            .PesquisarAsync(pedido ?? new PesquisaRequest(""), ExecutionContextReader.Identity(this), token);
        return Ok(resultado);
    }

    /// <summary>Consumo (tentativas da resposta) da pesquisa pertencente ao solicitante/contexto autenticado.</summary>
    /// <param name="id">Execução local.</param>
    /// <param name="token">Cancelamento HTTP.</param>
    /// <returns>Tentativas e métricas conhecidas, sem pergunta, trechos ou resposta.</returns>
    [HttpGet("{id:guid}/consumo")]
    public Task<IActionResult> Consumption(Guid id, CancellationToken token) => ExecutionContextReader.ConsumptionAsync(this, id, OperationTypes.Pesquisa, token);
}

/// <summary>Identidade da execução a partir do transporte e consulta de consumo isolada por dono e tipo.</summary>
internal static class ExecutionContextReader
{
    public static ExecutionIdentity Identity(ControllerBase controller)
    {
        var subject = controller.User.FindFirst("sub")?.Value;
        if (string.IsNullOrWhiteSpace(subject)) { throw new AnalysisException("IDENTITY_REQUIRED"); }
        return new((Guid)controller.HttpContext.Items["ExecutionId"]!, controller.HttpContext.TraceIdentifier, subject,
            controller.User.FindFirst("organization_id")?.Value);
    }

    public static async Task<IActionResult> ConsumptionAsync(ControllerBase controller, Guid id, string operationType, CancellationToken token)
    {
        controller.Response.Headers.CacheControl = "no-store";
        var identity = Identity(controller);
        var attempts = await controller.HttpContext.RequestServices.GetRequiredService<IAnalysisLedger>()
            .ReadAsync(id, identity.PrincipalId, identity.OrganizationId, operationType, token);
        return controller.Ok(new
        {
            contractVersion = "1.0",
            executionId = id,
            operationType,
            correlationId = identity.CorrelationId,
            attempts,
            attemptCount = attempts.Length,
            unknownCostAttempts = attempts.Count(item => item.EstimatedCost is null && item.ProviderReportedCost is null),
            byModel = attempts.GroupBy(attempt => attempt.Model).Select(group => new
            {
                model = group.Key,
                attemptCount = group.Count(),
                knownInputTokens = group.Any(attempt => attempt.InputTokens.HasValue) ? group.Sum(attempt => attempt.InputTokens) : null,
                knownOutputTokens = group.Any(attempt => attempt.OutputTokens.HasValue) ? group.Sum(attempt => attempt.OutputTokens) : null,
                unknownUsageAttempts = group.Count(attempt => attempt.InputTokens is null || attempt.OutputTokens is null)
            })
        });
    }
}
