using System.ClientModel;
using Api.Agente.Analise;
using Api.Agente.Llm;
using Microsoft.Extensions.Options;

namespace Api.Agente.Infrastructure.Consumption;

/// <summary>
/// Executa o gerador com tentativas finitas, registrando intenção antes de cada chamada e uso/custo depois,
/// inclusive em falhas. A saída só é aceita depois do validador do fluxo (resumo ou resposta).
/// </summary>
internal sealed class MeasuredLlm(IGeradorLlm provider, IAnalysisLedger ledger, IOptions<LlmOptions> configured)
{
    public const string OutputInvalid = "LLM_OUTPUT_INVALID";

    public async Task<T> GenerateAsync<T>(ExecutionIdentity identity, LlmPrompt prompt, Func<string, T> validate, CancellationToken token)
    {
        var options = configured.Value;
        for (var attempt = 1; attempt <= options.MaxAttempts; attempt++)
        {
            token.ThrowIfCancellationRequested();
            var id = await ledger.BeginAttemptAsync(identity, options.Model, prompt.Version, token);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(options.TimeoutSeconds));
            LlmResponse? response = null;
            T? accepted = default;
            Exception? failure = null;
            try
            {
                response = await provider.GenerateAsync(prompt, timeout.Token);
                if (response.State != "succeeded" || response.Json is null) { throw new AnalysisException("LLM_" + response.State.ToUpperInvariant()); }
                if (response.Json.Length > options.MaxOutputCharacters) { throw new AnalysisException(OutputInvalid); }
                accepted = validate(response.Json);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException) { failure = exception; }
            using var recording = new CancellationTokenSource(TimeSpan.FromSeconds(options.TimeoutSeconds));
            // Falha ao salvar mantém intenção pending e impede nova tentativa automática.
            await ledger.FinishAttemptAsync(id, token.IsCancellationRequested ? "cancelled" : failure is OperationCanceledException ? "timeout" : failure is null ? "succeeded" : "failed",
                response, options.Pricing.ToPrice()?.Estimate(response), recording.Token);
            token.ThrowIfCancellationRequested();
            if (failure is null) { return accepted!; }
            var retry = failure is OperationCanceledException or AnalysisException { Code: OutputInvalid } ||
                failure is ClientResultException { Status: 408 or 429 or >= 500 };
            if (!retry || attempt == options.MaxAttempts)
            {
                throw new AnalysisException(failure is AnalysisException known ? known.Code : failure is OperationCanceledException ? "LLM_TIMEOUT" : "LLM_UNAVAILABLE");
            }
            await Task.Delay(options.RetryDelayMilliseconds, token);
        }
        throw new AnalysisException("LLM_NOT_CONFIGURED");
    }
}
