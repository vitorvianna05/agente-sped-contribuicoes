using A2A;
using Api.Agente.A2a;
using Api.Agente.A2a.Contracts;
using Api.Agente.Contracts;
using Api.Agente.Domain.Validacao;
using Api.Agente.Infrastructure;
using Api.Agente.Tests.Fixtures;
using Api.Agente.Validacao;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Api.Agente.Tests.Unit;

/// <summary>AA003, AA004 e AA006 sem HTTP: texto SPED, idempotência, opções e mapeamento para o contrato SOFIA.</summary>
public sealed class SofiaAdaptacaoTests
{
    private static readonly AgenteSofia Agente = new(SofiaFixtures.AgentId, "Agente SPED");

    /// <summary>Texto da SOFIA e upload de bytes produzem o mesmo documento: mesmas linhas, campos, CRLF e acentos.</summary>
    [Fact, Trait("Category", "Unit")]
    public async Task TextoDaSofiaEhLidoComoOUploadOriginal()
    {
        var parser = new SpedParser(Options.Create(new AgenteOptions { Limits = new() { MaxRequestBytes = 200000, TimeoutSeconds = 5 } }),
            Options.Create(new SpedParserOptions { MaxLineBytes = 512, MaxRecords = 1000, MaxFieldsPerRecord = 64, MaxIssues = 20 }));
        var token = TestContext.Current.CancellationToken;
        var upload = await parser.ReadAsync(new MemoryStream(AnalysisFixtures.Sample), token);
        await using var texto = SofiaSpedText.ParaStream(SofiaFixtures.TextoSped);
        var sofia = await parser.ReadAsync(texto, token);
        Assert.Equal(upload.Sha256, sofia.Sha256);
        Assert.Equal(upload.PhysicalLineCount, sofia.PhysicalLineCount);
        Assert.Equal(upload.Records.Select(r => (r.LineNumber, r.RawLine, r.LineEnding)), sofia.Records.Select(r => (r.LineNumber, r.RawLine, r.LineEnding)));
        Assert.Contains(sofia.Records, r => r.RawLine.Contains("COMÉRCIO", StringComparison.Ordinal));
    }

    /// <summary>Caractere fora do Latin-1 falha com a linha, sem substituição por "?".</summary>
    [Theory, Trait("Category", "Unit")]
    [InlineData("|0000|€|\r\n", 1)]
    [InlineData("|0000|006|\r\n|0001|0|\r\n|0100|Ω|\r\n", 3)]
    [InlineData("﻿|0000|006|\r\n", 1)]
    public void TextoForaDoLatin1Falha(string texto, int linha)
    {
        var erro = Assert.Throws<SpedReadException>(() => SofiaSpedText.ParaStream(texto));
        Assert.Equal(SofiaSpedText.TextoNaoLatin1, erro.Code);
        Assert.Equal(linha, erro.LineNumber);
    }

    /// <summary>Status SOFIA: tudo completed → concluido; algum utilizável → parcial; nada utilizável → erro com código.</summary>
    [Theory, Trait("Category", "Unit")]
    [InlineData("completed", "completed", "concluido", null)]
    [InlineData("completed", "partial", "parcial", null)]
    [InlineData("partial", "failed", "parcial", "STRUCTURAL_FAILURE")]
    [InlineData("failed", "unsupported", "erro", "STRUCTURAL_FAILURE")]
    [InlineData("unsupported", "unsupported", "erro", "LAYOUT_NOT_SUPPORTED")]
    public void StatusDoResultadoSegueOsDocumentos(string primeiro, string segundo, string status, string? erro)
    {
        var solicitacao = SofiaFixtures.Solicitacao(new("a", "a.txt", "x"), new("b", "b.txt", "y"));
        var resultado = SofiaResultadoMapper.Mapear(solicitacao, [Documento(solicitacao.Documentos[0], primeiro), Documento(solicitacao.Documentos[1], segundo)], Agente);
        SofiaContrato.ValidarResultado(resultado, solicitacao, SofiaFixtures.AgentId);
        Assert.Equal(status, resultado.Status);
        Assert.Equal(erro, resultado.Erro?.Codigo);
        Assert.EndsWith(SofiaResultadoMapper.AvisoConformidade, resultado.Analise, StringComparison.Ordinal);
    }

    /// <summary>Ocorrências viram achados únicos, ligados ao documento, com evidência tirada do próprio arquivo e sem severidade.</summary>
    [Fact, Trait("Category", "Unit")]
    public void OcorrenciasViramAchadosRastreaveis()
    {
        var solicitacao = SofiaFixtures.Solicitacao(new DocumentoSofia("doc-a", "a.txt", "x"));
        Ocorrencia[] ocorrencias =
        [
            new("EFD.C100.001", 1, Severidade.Erro, "campo", "Valor divergente.", 12, "C100", "VL_DOC", "11,00", "10,00", "guia"),
            new("EFD.C100.001", 1, Severidade.Erro, "campo", "Valor divergente.", 12, "C100", "VL_MERC", "5,00", "4,00", "guia"),
            new("EFD.ARQ.009", 1, Severidade.Alerta, "arquivo", "Sem linha.", null, null, null, null, null, "guia")
        ];
        var resultado = SofiaResultadoMapper.Mapear(solicitacao, [Documento(solicitacao.Documentos[0], "completed", ocorrencias)], Agente);
        SofiaContrato.ValidarResultado(resultado, solicitacao, SofiaFixtures.AgentId);
        Assert.Equal(["d1-EFD.C100.001-L12", "d1-EFD.C100.001-L12-2", "d1-EFD.ARQ.009-L0"], resultado.Achados.Select(a => a.IdAchado));
        Assert.All(resultado.Achados, a => { Assert.Equal(["doc-a"], a.IdDocumentos); Assert.Null(a.Severidade); });
        Assert.Equal("linha 12; registro C100; campo VL_DOC; encontrado '10,00'; esperado '11,00'", resultado.Achados[0].Evidencias[0]);
        Assert.Contains("2 erro(s), 1 alerta(s)", resultado.Analise, StringComparison.Ordinal);
    }

    /// <summary>Mesmo digest reaproveita (também em andamento, uma só execução); digest diferente conflita; failed executa de novo.</summary>
    [Fact, Trait("Category", "Unit")]
    public async Task IdempotenciaReaproveitaConflitaERefazFalha()
    {
        var idempotencia = new SofiaIdempotencia(Options.Create(new SofiaOptions { MaxTarefasEmMemoria = 10 }));
        var execucoes = 0;
        var liberar = new TaskCompletionSource();
        async Task<AgentTask> Executar(TaskState estado)
        {
            Interlocked.Increment(ref execucoes);
            await liberar.Task;
            return new AgentTask { Id = Guid.NewGuid().ToString(), Status = new AgentTaskStatus { State = estado } };
        }

        var primeira = idempotencia.ExecutarAsync("p\nid-1", "d1", () => Executar(TaskState.Completed));
        var concorrente = idempotencia.ExecutarAsync("p\nid-1", "d1", () => Executar(TaskState.Completed));
        await Assert.ThrowsAsync<SofiaIdempotenciaException>(() => idempotencia.ExecutarAsync("p\nid-1", "d2", () => Executar(TaskState.Completed)));
        liberar.SetResult();
        Assert.Equal((await primeira).Tarefa.Id, (await concorrente).Tarefa.Id);
        Assert.True((await concorrente).Reaproveitada);
        Assert.Equal(1, execucoes);

        var falha = await idempotencia.ExecutarAsync("p\nid-2", "d1", () => Executar(TaskState.Failed));
        var retry = await idempotencia.ExecutarAsync("p\nid-2", "d1", () => Executar(TaskState.Completed));
        Assert.NotEqual(falha.Tarefa.Id, retry.Tarefa.Id);
        Assert.False(retry.Reaproveitada);
    }

    /// <summary>Ligado exige identidade, URL /a2a (HTTPS fora de Development/Testing) e limites; desligado não exige nada.</summary>
    [Theory, Trait("Category", "Unit")]
    [InlineData("Production", "https://agente.exemplo/a2a", true)]
    [InlineData("Production", "http://agente:8080/a2a", false)]
    [InlineData("Development", "http://agente:8080/a2a", true)]
    [InlineData("Production", "https://agente.exemplo/outro", false)]
    [InlineData("Production", "https://agente.exemplo/a2a?x=1", false)]
    public void OpcoesSaoValidadasQuandoLigado(string ambiente, string url, bool valido)
    {
        var opcoes = new SofiaOptions
        {
            Enabled = true,
            AgentId = "agente-sped",
            AgentName = "Agente",
            PublicUrl = url,
            MaxDocumentos = 1,
            MaxCaracteresPorDocumento = 10,
            MaxCaracteresTotal = 10,
            MaxCaracteresPergunta = 10,
            MaxTarefasEmMemoria = 1
        };
        var validador = new SofiaOptionsValidator(new Ambiente(ambiente));
        Assert.Equal(valido, validador.Validate(null, opcoes).Succeeded);
        Assert.False(validador.Validate(null, opcoes.Ajustar(o => o.AgentId = "Agente Com Espaço")).Succeeded);
        Assert.False(validador.Validate(null, opcoes.Ajustar(o => o.MaxCaracteresTotal = 5)).Succeeded);
        Assert.True(validador.Validate(null, new SofiaOptions()).Succeeded);
    }

    private static ResultadoDocumentoSofia Documento(DocumentoSofia documento, string status, Ocorrencia[]? ocorrencias = null)
    {
        ocorrencias ??= [];
        var falhou = status is "failed" or "unsupported";
        var codigo = status == "unsupported" ? "LAYOUT_NOT_SUPPORTED" : falhou ? "STRUCTURAL_FAILURE" : null;
        return new(documento, new AnaliseResult(AnaliseResult.Versao, Guid.NewGuid(), "c", status, codigo, null, new("v1", [], []), ocorrencias,
            ContagemOcorrencias.De(ocorrencias), false, null, ["FISCAL_SUFFICIENCY_NOT_ASSESSED"], true,
            codigo is null ? null : Analise.CatalogoErros.Explicar(codigo)));
    }

    private sealed class Ambiente(string nome) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = nome;
        public string ApplicationName { get; set; } = "Api.Agente";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }
}

internal static class SofiaOptionsTestExtensions
{
    public static SofiaOptions Ajustar(this SofiaOptions origem, Action<SofiaOptions> ajuste)
    {
        var copia = new SofiaOptions
        {
            Enabled = origem.Enabled,
            AgentId = origem.AgentId,
            AgentName = origem.AgentName,
            PublicUrl = origem.PublicUrl,
            MaxDocumentos = origem.MaxDocumentos,
            MaxCaracteresPorDocumento = origem.MaxCaracteresPorDocumento,
            MaxCaracteresTotal = origem.MaxCaracteresTotal,
            MaxCaracteresPergunta = origem.MaxCaracteresPergunta,
            MaxTarefasEmMemoria = origem.MaxTarefasEmMemoria
        };
        ajuste(copia);
        return copia;
    }
}
