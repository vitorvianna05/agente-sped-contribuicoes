using Api.Agente.A2a.Contracts;
using Api.Agente.Tests.Fixtures;

namespace Api.Agente.Tests.Integration;

/// <summary>
/// AA008: SOFIA simulada em outro processo, com o cliente oficial A2A, contra duas instâncias reais da Api.Agente
/// e um agente fora do ar. Descoberta por card, whitelist, correlação, idempotência e isolamento de falhas.
/// </summary>
public sealed class SofiaInteroperabilityTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Dois agentes respondem com os próprios IDs e resultados; o agente fora do ar falha sem derrubar a execução.</summary>
    [Fact, Trait("Category", "Integration")]
    public async Task SofiaAgregaAgentesIndependentes()
    {
        var ledgerSped = new MemoryAnalysisLedger();
        var ledgerFiscal = new MemoryAnalysisLedger();
        var (sped, baseSped, endpointSped) = SofiaFixtures.Publicado(ledgerSped, "agente-sped");
        var (fiscal, baseFiscal, endpointFiscal) = SofiaFixtures.Publicado(ledgerFiscal, "agente-fiscal");
        await using var _ = sped;
        await using var __ = fiscal;
        using (sped.CreateClient()) { }
        using (fiscal.CreateClient()) { }
        var offline = $"http://127.0.0.1:{SofiaFixtures.PortaLivre()}";
        var documentos = new DocumentoSofia[]
        {
            new("doc-1", "efd-2024-01.txt", SofiaFixtures.TextoSped, "text/plain"),
            new("doc-2", "efd-2024-01-copia.txt", SofiaFixtures.TextoSped.Replace("|9999|", "|9998|", StringComparison.Ordinal), "text/plain")
        };

        var execucao = await SofiaClientProcess.RunAsync(new PedidoSofia(
        [
            new("agente-sped", baseSped, endpointSped, SofiaFixtures.Token(sped)),
            new("agente-fiscal", baseFiscal, endpointFiscal, SofiaFixtures.Token(fiscal)),
            new("agente-offline", offline, offline + "/a2a", "token-sintetico")
        ], documentos, "Verifique a estrutura dos arquivos."), Token);

        var porAgente = execucao.Agentes.ToDictionary(item => item.IdAgente);
        foreach (var (id, ledger) in new[] { ("agente-sped", ledgerSped), ("agente-fiscal", ledgerFiscal) })
        {
            var resposta = porAgente[id];
            Assert.Equal("sucesso", resposta.Estado);
            Assert.True(resposta.ReplayMesmaTarefa);
            var resultado = resposta.Resultado!;
            Assert.Equal(execucao.IdExecucao, resultado.IdExecucao);
            Assert.Equal(resposta.IdSolicitacao, resultado.IdSolicitacao);
            Assert.Equal(id, resultado.Agente.IdAgente);
            // Os dois documentos chegam inteiros e rastreáveis: um passa a estrutura, o outro não (9998 no lugar de 9999).
            Assert.Contains("doc-1", resultado.Analise, StringComparison.Ordinal);
            Assert.Contains("doc-2", resultado.Analise, StringComparison.Ordinal);
            Assert.Equal("parcial", resultado.Status);
            Assert.Equal(2, ledger.Executions.Count);
        }

        Assert.NotEqual(porAgente["agente-sped"].IdSolicitacao, porAgente["agente-fiscal"].IdSolicitacao);
        Assert.Equal(("falha", "AGENTE_INDISPONIVEL"), (porAgente["agente-offline"].Estado, porAgente["agente-offline"].Codigo));
    }

    /// <summary>Card com URL diferente da registrada não recebe documentos; credencial sem escopo é recusada.</summary>
    [Fact, Trait("Category", "Integration")]
    public async Task WhitelistEAutorizacaoProtegemOsDocumentos()
    {
        var ledger = new MemoryAnalysisLedger();
        var (host, baseUrl, endpoint) = SofiaFixtures.Publicado(ledger, "agente-sped");
        await using var _ = host;
        using (host.CreateClient()) { }

        var execucao = await SofiaClientProcess.RunAsync(new PedidoSofia(
        [
            new("agente-sped", baseUrl, "http://127.0.0.1:9/a2a", SofiaFixtures.Token(host)),
            new("agente-sped", baseUrl, endpoint, SofiaFixtures.Token(host, scope: "analysis.execute"))
        ], [new("doc-1", "efd.txt", SofiaFixtures.TextoSped)], "Analise."), Token);

        Assert.Equal(["CARD_NAO_CONFIAVEL", "ACESSO_NEGADO"], execucao.Agentes.Select(item => item.Codigo));
        Assert.Empty(ledger.Executions);
    }
}
