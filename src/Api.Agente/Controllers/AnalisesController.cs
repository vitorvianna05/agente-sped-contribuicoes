using Api.Agente.Analise;
using Api.Agente.Infrastructure.OpenApi;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Agente.Controllers;

/// <summary>Análise de arquivo (contrato 2.1): só o arquivo, catálogo de regras e resumo opcional; sem RAG.</summary>
[ApiController, Route("api/v1/analises"), Authorize(Policy = "analysis.execute")]
public sealed class AnalisesController : ControllerBase
{
    private static readonly string[] Charsets = ["iso-8859-1", "latin1", "latin-1"];

    /// <summary>Analisa arquivo Latin-1 enviado diretamente no corpo, sem identidade no payload.</summary>
    /// <param name="resumo">Gera resumo por LLM a partir dos resultados (padrão true).</param>
    /// <param name="token">Cancelamento HTTP.</param>
    /// <returns>Ocorrências, regras executadas e não realizadas, resumo opcional e limitações.</returns>
    [HttpPost, Consumes("text/plain", "application/octet-stream"), OpenApiSpedUpload]
    public async Task<IActionResult> Analyze([FromQuery] bool resumo = true, CancellationToken token = default)
    {
        var charset = Request.GetTypedHeaders().ContentType?.Charset.Value;
        if (!string.IsNullOrWhiteSpace(charset) && !Charsets.Contains(charset.Trim('"'), StringComparer.OrdinalIgnoreCase))
        { throw new AnalysisException("ENCODING_NOT_SUPPORTED"); }
        Response.Headers.CacheControl = "no-store";
        var resultado = await HttpContext.RequestServices.GetRequiredService<AnaliseArquivoService>()
            .AnalisarAsync(Request.Body, resumo, ExecutionContextReader.Identity(this), token);
        return Ok(resultado);
    }

    /// <summary>Consumo (tentativas do resumo) da análise pertencente ao solicitante/contexto autenticado.</summary>
    /// <param name="id">Execução local.</param>
    /// <param name="token">Cancelamento HTTP.</param>
    /// <returns>Tentativas e métricas conhecidas, sem arquivo, prompt ou resumo.</returns>
    [HttpGet("{id:guid}/consumo")]
    public Task<IActionResult> Consumption(Guid id, CancellationToken token) => ExecutionContextReader.ConsumptionAsync(this, id, OperationTypes.Analise, token);
}
