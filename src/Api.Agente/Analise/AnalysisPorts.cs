using Api.Agente.Contracts;
using Api.Agente.Llm;

namespace Api.Agente.Analise;

internal sealed record ExecutionIdentity(Guid ExecutionId, string CorrelationId, string PrincipalId, string? OrganizationId);

/// <summary>Tipos de execução registrados no ledger (constitution 1.2.0: dois fluxos).</summary>
internal static class OperationTypes
{
    public const string Analise = "analise";
    public const string Pesquisa = "pesquisa";
}

/// <summary>Chamada ao gerador: instruções e schema versionados, dados do usuário/arquivo sempre como payload não confiável.</summary>
internal sealed record LlmPrompt(string Version, string Instructions, string SchemaName, string Schema, string Payload);

internal sealed record LlmResponse(string? Json, long? InputTokens, long? OutputTokens, string State, long? CachedInputTokens = null);

internal sealed record ConsumptionAttempt(Guid AttemptId, string State, string Model, string PromptVersion,
    DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, long? InputTokens, long? OutputTokens,
    decimal? EstimatedCost, string? EstimatedCurrency, decimal? ProviderReportedCost, string? Currency,
    string? PriceReference, string? PriceVersion, long? CachedInputTokens = null)
{
    public double? DurationMilliseconds => FinishedAt.HasValue ? (FinishedAt.Value - StartedAt).TotalMilliseconds : null;
}

internal interface IGeradorLlm
{
    Task<LlmResponse> GenerateAsync(LlmPrompt prompt, CancellationToken cancellationToken);
}

internal interface IAnalysisLedger
{
    Task StartAsync(ExecutionIdentity identity, string operationType, CancellationToken token);
    /// <summary>Abre a execução se ainda não existir (exceções antes do caso de uso); idempotente.</summary>
    Task EnsureStartedAsync(ExecutionIdentity identity, string operationType, CancellationToken token);
    Task RecordKnowledgeAsync(ExecutionIdentity identity, KnowledgeTrace trace, CancellationToken token);
    Task<Guid> BeginAttemptAsync(ExecutionIdentity identity, string model, string promptVersion, CancellationToken token);
    Task FinishAttemptAsync(Guid attemptId, string state, LlmResponse? usage, LlmCost? cost, CancellationToken token);
    Task CompleteAsync(ExecutionIdentity identity, string state, string? code, CancellationToken token);
    Task<ConsumptionAttempt[]> ReadAsync(Guid executionId, string principal, string? organization, string operationType, CancellationToken token);
}

internal sealed class AnalysisException(string code) : Exception(code)
{
    public string Code { get; } = code;
}
