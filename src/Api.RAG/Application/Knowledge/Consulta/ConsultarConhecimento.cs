using System.Security.Claims;
using Api.RAG.Application.Knowledge.Ports;
using Api.RAG.Domain.Knowledge;

namespace Api.RAG.Application.Knowledge.Consulta;

internal sealed class ConsultarConhecimento(IKnowledgeStore store, IKnowledgeAccess access, IEmbeddingProviderFactory embeddings, TimeProvider clock)
{
    public Task<EvidenceOutcome> SearchAsync(string query, string type, string layout, ClaimsPrincipal principal, string correlation, CancellationToken cancellationToken) =>
        ExecuteAsync(principal, correlation, async (operation, token) =>
        {
            if (string.IsNullOrWhiteSpace(type) || string.IsNullOrWhiteSpace(layout))
            {
                return new EvidenceOutcome("invalid_context", [], "CONTEXT_REQUIRED");
            }

            if (string.IsNullOrWhiteSpace(query) || query.Length > access.QueryLimit || type.Length > access.QueryLimit || layout.Length > access.QueryLimit)
            {
                return new EvidenceOutcome("invalid_context", [], "INVALID_CONTEXT");
            }

            // Configuração atual, sem perfil nem conferência com o banco. Gerações de outro modelo/dimensão ficam fora da busca.
            var configuration = access.ProcessingConfiguration();
            var response = await embeddings.Create(configuration).GenerateAsync(new EmbeddingRequest(operation, correlation, query.ReplaceLineEndings("\n"),
                configuration.EmbeddingProvider, configuration.EmbeddingModel, configuration.EmbeddingDimensions), token);
            var found = await store.SearchAsync(response.Vector, query.ReplaceLineEndings("\n"), configuration, access.TopK, access.Threshold,
                type, layout, token);
            if (found.Length == 0)
            {
                return new EvidenceOutcome("insufficient_evidence", [], "NO_ELIGIBLE_EVIDENCE");
            }
            // Consulta fora do assunto dos documentos: nenhum trecho próximo o bastante, nada é devolvido (ADR 0012).
            if (access.MinTopScore is { } minimo && found.Max(evidence => evidence.Score ?? double.NegativeInfinity) < minimo)
            {
                return new EvidenceOutcome("insufficient_evidence", [], "BELOW_RELEVANCE_THRESHOLD");
            }
            return new EvidenceOutcome("evidence_found", found, "FISCAL_SUFFICIENCY_NOT_ASSESSED");
        }, cancellationToken);

    public Task<EvidenceOutcome> ResolveAsync(Guid reference, ClaimsPrincipal principal, string correlation, CancellationToken cancellationToken) =>
        ExecuteAsync(principal, correlation, async (_, token) =>
        {
            var (evidence, purged) = await store.ResolveAsync(reference, token);
            return evidence is null ? new EvidenceOutcome("reference_unavailable", [], purged ? "REFERENCE_PURGED" : "REFERENCE_NOT_FOUND")
                : new EvidenceOutcome("evidence_found", [evidence], "HISTORICAL_REFERENCE_NOT_CURRENT_AUTHORITY");
        }, cancellationToken);

    private async Task<EvidenceOutcome> ExecuteAsync(ClaimsPrincipal principal, string correlation,
        Func<Guid, CancellationToken, Task<EvidenceOutcome>> action, CancellationToken cancellationToken)
    {
        var actor = await access.RequireAsync(principal, "knowledge.read", cancellationToken);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(access.QueryTimeout);
        Guid? operation = null;
        EvidenceOutcome result;
        try
        {
            operation = await store.BeginQueryAsync(actor.Principal, actor.Organization, correlation, clock.GetUtcNow(), deadline.Token);
            result = await action(operation.Value, deadline.Token);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            if (operation is { } cancelledId)
            {
                using var recording = new CancellationTokenSource(access.QueryTimeout);
                await store.AuditQueryAsync(cancelledId, actor.Principal, actor.Organization, correlation, "cancelled", clock.GetUtcNow(), recording.Token);
            }
            throw;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            var code = exception is OperationCanceledException ? "OPERATION_TIMEOUT" : exception is KnowledgeException domain ? domain.Code : "DEPENDENCY_UNAVAILABLE";
            result = new EvidenceOutcome("technical_failure", [], "KNOWLEDGE_NOT_RETRIEVED", code);
        }
        if (operation is { } id)
        {
            using var completion = new CancellationTokenSource(access.QueryTimeout);
            try { await store.AuditQueryAsync(id, actor.Principal, actor.Organization, correlation, result.Status, clock.GetUtcNow(), completion.Token); }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            { return new EvidenceOutcome("technical_failure", [], "KNOWLEDGE_NOT_RETRIEVED", "DEPENDENCY_UNAVAILABLE"); }
        }
        return result;
    }
}
