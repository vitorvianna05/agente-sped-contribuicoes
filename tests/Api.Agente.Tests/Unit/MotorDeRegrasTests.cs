using Api.Agente.Domain;
using Api.Agente.Domain.Validacao;
using Api.Agente.Validacao;
using Api.Agente.Validacao.Leiaute;
using Microsoft.Extensions.Options;

namespace Api.Agente.Tests.Unit;

/// <summary>AG017: ordem por dependência, ativação, regras não realizadas e truncamento, sem HTTP/LLM/SQL.</summary>
public sealed class MotorDeRegrasTests
{
    private static readonly ContextoValidacao Contexto = new(new SpedDocument("iso-8859-1", "hash", 1, 1, "006", [], []), EsquemaLeiaute.Efd006, []);

    /// <summary>Dependente roda depois da dependência mesmo declarado antes; falha com erro bloqueia o dependente.</summary>
    [Fact, Trait("Category", "Unit")]
    public void DependenciaComErroBloqueiaDependente()
    {
        var ordem = new List<string>();
        var motor = Motor(new Fake(ordem, "EFD.T.002", 0, "EFD.T.001"), new Fake(ordem, "EFD.T.001", 1), new Fake(ordem, "EFD.T.003", 0));
        var resultado = motor.Executar(Contexto);
        Assert.Equal(["EFD.T.001", "EFD.T.003"], ordem);
        Assert.Equal(["EFD.T.001", "EFD.T.003"], resultado.Executed);
        Assert.Equal(MotivoNaoRealizada.DependenciaFalhou, Assert.Single(resultado.NotPerformed).Reason);
        Assert.True(resultado.Falhou("EFD.T.001"));
    }

    /// <summary>Regra desativada fica não realizada e bloqueia dependentes, sem contar como aprovada.</summary>
    [Fact, Trait("Category", "Unit")]
    public void RegraDesativadaNaoContaComoAprovada()
    {
        var ordem = new List<string>();
        var opcoes = new ValidacaoOptions { Regras = { ["EFD.T.001"] = new() { Ativa = false } } };
        var resultado = new MotorDeRegras([new Fake(ordem, "EFD.T.001", 0), new Fake(ordem, "EFD.T.002", 0, "EFD.T.001")], Options.Create(opcoes)).Executar(Contexto);
        Assert.Empty(ordem);
        Assert.Equal([MotivoNaoRealizada.Desativada, MotivoNaoRealizada.DependenciaFalhou], resultado.NotPerformed.Select(item => item.Reason));
    }

    /// <summary>Ocorrências acima do limite são truncadas e sinalizadas; alerta não bloqueia dependentes.</summary>
    [Fact, Trait("Category", "Unit")]
    public void TruncaOcorrenciasEAlertaNaoBloqueia()
    {
        var ordem = new List<string>();
        var resultado = new MotorDeRegras([new Fake(ordem, "EFD.T.001", 5, severidade: Severidade.Alerta), new Fake(ordem, "EFD.T.002", 0, "EFD.T.001")],
            Options.Create(new ValidacaoOptions { MaxOcorrencias = 3 })).Executar(Contexto);
        Assert.Equal(3, resultado.Findings.Length);
        Assert.True(resultado.FindingsTruncated);
        Assert.Contains("EFD.T.002", resultado.Executed);
    }

    /// <summary>Ciclo, dependência inexistente ou definição inválida falham ao montar o catálogo.</summary>
    [Fact, Trait("Category", "Unit")]
    public void CatalogoInvalidoFalhaNoStartup()
    {
        var ordem = new List<string>();
        Assert.Throws<InvalidOperationException>(() => Motor(new Fake(ordem, "EFD.T.001", 0, "EFD.T.002"), new Fake(ordem, "EFD.T.002", 0, "EFD.T.001")));
        Assert.Throws<InvalidOperationException>(() => Motor(new Fake(ordem, "EFD.T.001", 0, "EFD.T.999")));
        Assert.Throws<InvalidOperationException>(() => Motor(new Fake(ordem, "SEM.PREFIXO", 0)));
        Assert.Equal(39, Motor(Validacao.Regras.CatalogoRegras.Todas()).Catalogo.Count);
    }

    private static MotorDeRegras Motor(params IRegraValidacao[] regras) => new(regras, Options.Create(new ValidacaoOptions()));

    private sealed class Fake(List<string> ordem, string codigo, int ocorrencias, string? dependencia = null, string severidade = Severidade.Erro) : IRegraValidacao
    {
        public RegraDefinicao Definicao { get; } = new(codigo, 1, severidade, Categoria.Estrutural, "fonte sintética", dependencia is null ? [] : [dependencia]);

        public ResultadoRegra Executar(ContextoValidacao contexto)
        {
            ordem.Add(codigo);
            return new(Enumerable.Range(1, ocorrencias).Select(linha => new Ocorrencia(codigo, 1, severidade, Categoria.Estrutural, "sintética", linha, null, null, null, null, "fonte")).ToArray());
        }
    }
}
