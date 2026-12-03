using Api.Agente.Domain.Validacao;
using Microsoft.Extensions.Options;

namespace Api.Agente.Validacao;

/// <summary>Regra do catálogo: definição imutável e execução determinística sobre o contexto.</summary>
internal interface IRegraValidacao
{
    RegraDefinicao Definicao { get; }
    ResultadoRegra Executar(ContextoValidacao contexto);
}

internal sealed class ValidacaoOptions
{
    public int MaxOcorrencias { get; set; } = 500;
    /// <summary>Ocorrências enviadas ao resumo (as mais graves primeiro); o resultado completo não é afetado.</summary>
    public int MaxOcorrenciasResumo { get; set; } = 100;
    public Dictionary<string, RegraConfiguracao> Regras { get; set; } = [];
}

internal sealed class RegraConfiguracao
{
    public bool Ativa { get; set; } = true;
}

/// <summary>
/// Executa o catálogo em ordem de dependência. Regra desativada, com dependência que falhou com erro
/// ou não realizada fica em NotPerformed, nunca como aprovada. Ocorrências acima do limite são truncadas.
/// </summary>
internal sealed class MotorDeRegras
{
    public const string VersaoCatalogo = "efd-006-v1";
    private readonly IRegraValidacao[] ordenadas;
    private readonly IOptions<ValidacaoOptions> opcoes;

    public MotorDeRegras(IEnumerable<IRegraValidacao> regras, IOptions<ValidacaoOptions> opcoes)
    {
        this.opcoes = opcoes;
        ordenadas = Ordenar(regras.ToArray());
    }

    public IReadOnlyList<RegraDefinicao> Catalogo => ordenadas.Select(regra => regra.Definicao).ToArray();

    public ResultadoValidacao Executar(ContextoValidacao contexto)
    {
        var configuracao = opcoes.Value;
        var executadas = new List<string>();
        var naoRealizadas = new List<RegraNaoRealizada>();
        var ocorrencias = new List<Ocorrencia>();
        var bloqueadas = new HashSet<string>(StringComparer.Ordinal);
        foreach (var regra in ordenadas)
        {
            var definicao = regra.Definicao;
            if (configuracao.Regras.TryGetValue(definicao.Codigo, out var ajuste) && !ajuste.Ativa)
            {
                naoRealizadas.Add(new(definicao.Codigo, MotivoNaoRealizada.Desativada, []));
                bloqueadas.Add(definicao.Codigo);
                continue;
            }
            if (definicao.Dependencias.Any(bloqueadas.Contains))
            {
                naoRealizadas.Add(new(definicao.Codigo, MotivoNaoRealizada.DependenciaFalhou, []));
                bloqueadas.Add(definicao.Codigo);
                continue;
            }
            var resultado = regra.Executar(contexto);
            executadas.Add(definicao.Codigo);
            ocorrencias.AddRange(resultado.Ocorrencias);
            if (resultado.Parcial is not null) { naoRealizadas.Add(resultado.Parcial); }
            if (resultado.Ocorrencias.Any(item => item.Severity == Severidade.Erro)) { bloqueadas.Add(definicao.Codigo); }
        }
        var limite = Math.Max(1, configuracao.MaxOcorrencias);
        return new(VersaoCatalogo, executadas.ToArray(), naoRealizadas.ToArray(), ocorrencias.Take(limite).ToArray(), ocorrencias.Count > limite);
    }

    /// <summary>Ordem topológica estável; ciclo, duplicidade ou dependência inexistente falham no startup.</summary>
    private static IRegraValidacao[] Ordenar(IRegraValidacao[] regras)
    {
        foreach (var regra in regras) { regra.Definicao.Validar(); }
        var porCodigo = regras.ToDictionary(regra => regra.Definicao.Codigo, StringComparer.Ordinal);
        if (regras.SelectMany(regra => regra.Definicao.Dependencias).Any(dependencia => !porCodigo.ContainsKey(dependencia)))
        { throw new InvalidOperationException("Dependência de regra inexistente no catálogo."); }
        var ordem = new List<IRegraValidacao>();
        var visitando = new HashSet<string>(StringComparer.Ordinal);
        var feitas = new HashSet<string>(StringComparer.Ordinal);
        foreach (var regra in regras) { Visitar(regra); }
        return ordem.ToArray();

        void Visitar(IRegraValidacao regra)
        {
            var codigo = regra.Definicao.Codigo;
            if (feitas.Contains(codigo)) { return; }
            if (!visitando.Add(codigo)) { throw new InvalidOperationException("Ciclo de dependência no catálogo: " + codigo); }
            foreach (var dependencia in regra.Definicao.Dependencias) { Visitar(porCodigo[dependencia]); }
            visitando.Remove(codigo);
            feitas.Add(codigo);
            ordem.Add(regra);
        }
    }
}
