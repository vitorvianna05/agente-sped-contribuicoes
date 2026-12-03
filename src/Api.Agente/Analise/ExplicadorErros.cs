using Api.Agente.Contracts;
using Api.Agente.Domain.Validacao;
using Api.Agente.Infrastructure.Consumption;
using Api.Agente.Llm;
using Microsoft.Extensions.Options;

namespace Api.Agente.Analise;

internal sealed class ExplicacaoErroOptions
{
    /// <summary>Permite explicar erros com o gerador; false mantém só o catálogo determinístico.</summary>
    public bool UsarIa { get; set; } = true;
    /// <summary>Ocorrências enviadas ao modelo junto com o código (as mais graves primeiro).</summary>
    public int MaxOcorrencias { get; set; } = 20;
}

/// <summary>
/// Explicação estruturada de erros (ADR 0006). Usa o gerador (prompt erro-v1, medido no ledger) quando permitido;
/// caso contrário, ou se a IA falhar, devolve o catálogo determinístico no mesmo formato.
/// </summary>
internal sealed class ExplicadorErros(MeasuredLlm llm, IAnalysisLedger ledger, IOptions<ExplicacaoErroOptions> options)
{
    public async Task<ErrorExplanation> ExplicarAsync(ExecutionIdentity? identity, string operacao, string status, string codigo,
        IReadOnlyList<Ocorrencia> ocorrencias, int? linha, bool permitirIa, bool garantirExecucao, CancellationToken token)
    {
        var basica = CatalogoErros.Explicar(codigo);
        if (identity is null || !permitirIa || !options.Value.UsarIa || CatalogoErros.SomenteSistema(codigo)) { return basica; }
        try
        {
            // Exceção antes do caso de uso: abre a execução para que o consumo da explicação fique auditado.
            if (garantirExecucao) { await ledger.EnsureStartedAsync(identity, operacao, token); }
            try
            {
                var payload = ExplicacaoValidator.Payload(operacao, status, basica, ocorrencias, linha, Math.Max(1, options.Value.MaxOcorrencias));
                var rascunho = await llm.GenerateAsync(identity, LlmPrompts.Erro(payload), ExplicacaoValidator.Read, token);
                return new(codigo, rascunho.Summary, rascunho.ProbableCause, rascunho.Impact, rascunho.Steps, ErrorExplanation.OrigemLlm);
            }
            finally
            {
                // Encerrar a execução como falha; se o caso de uso já a concluiu, o ledger recusa e mantemos o estado dele.
                if (garantirExecucao)
                {
                    try { await ledger.CompleteAsync(identity, "failed", codigo, token); }
                    catch (Exception exception) when (exception is AnalysisException or OperationCanceledException) { }
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return basica; }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // IA, auditoria ou rede indisponíveis: a resposta continua estruturada, com a origem "system".
            return basica;
        }
    }
}
