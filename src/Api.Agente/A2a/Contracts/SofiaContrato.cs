using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Api.Agente.A2a.Contracts;

/// <summary>Falha de contrato SOFIA com código estável; a mensagem nunca repete conteúdo recebido.</summary>
internal sealed class SofiaContratoException(string codigo, string mensagem, Exception? interna = null) : Exception(mensagem, interna)
{
    public string Codigo { get; } = codigo;
}

/// <summary>Limites finitos da solicitação. Excesso é rejeitado; nada é truncado.</summary>
internal sealed record LimitesSofia(int MaxBytesPayload, int MaxDocumentos, int MaxCaracteresPorDocumento, int MaxCaracteresTotal, int MaxCaracteresPergunta);

/// <summary>Leitura, validação e serialização do contrato de negócio SOFIA 1.0 (AA002).</summary>
internal static class SofiaContrato
{
    public const string Versao = "1.0";
    public const int MaxCaracteresIdentificador = 256;

    public const string JsonInvalido = "JSON_INVALIDO";
    public const string VersaoNaoSuportada = "VERSAO_NAO_SUPORTADA";
    public const string ContratoInvalido = "CONTRATO_INVALIDO";
    public const string CampoObrigatorio = "CAMPO_OBRIGATORIO";
    public const string CampoInvalido = "CAMPO_INVALIDO";
    public const string IdInvalido = "ID_INVALIDO";
    public const string DocumentoVazio = "DOCUMENTO_VAZIO";
    public const string DocumentoDuplicado = "DOCUMENTO_DUPLICADO";
    public const string LimiteExcedido = "LIMITE_EXCEDIDO";
    public const string CorrelacaoInvalida = "CORRELACAO_INVALIDA";
    public const string AgenteInvalido = "AGENTE_INVALIDO";
    public const string StatusInvalido = "STATUS_INVALIDO";
    public const string DocumentoDesconhecido = "DOCUMENTO_DESCONHECIDO";
    public const string AchadoDuplicado = "ACHADO_DUPLICADO";
    public const string SeveridadeInvalida = "SEVERIDADE_INVALIDA";
    public const string ErroInconsistente = "ERRO_INCONSISTENTE";

    private static readonly string[] StatusPermitidos = ["concluido", "parcial", "erro"];
    private static readonly string[] SeveridadesPermitidas = ["baixa", "media", "alta", "critica"];

    // Campos desconhecidos são ignorados na leitura: a v1 evolui com campos opcionais novos
    // (contrato, "evoluir de forma compatível"). Obrigatórios, tipos e nulos são estritos.
    public static JsonSerializerOptions JsonOptions { get; } = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>Lê o JSON do TextPart recebido e valida contra o contrato e os limites.</summary>
    public static SolicitacaoAnaliseSofia LerSolicitacao(string json, LimitesSofia limites)
    {
        ArgumentNullException.ThrowIfNull(json);
        ArgumentNullException.ThrowIfNull(limites);
        if (Encoding.UTF8.GetByteCount(json) > limites.MaxBytesPayload)
        {
            throw Falha(LimiteExcedido, "Solicitação acima do tamanho máximo aceito.");
        }

        var solicitacao = Ler<SolicitacaoAnaliseSofia>(json);
        ValidarSolicitacao(solicitacao, limites);
        return solicitacao;
    }

    /// <summary>Lê um resultado e confere correlação com a solicitação e o agente esperado.</summary>
    public static ResultadoAnaliseSofia LerResultado(string json, SolicitacaoAnaliseSofia origem, string idAgenteEsperado)
    {
        ArgumentNullException.ThrowIfNull(json);
        var resultado = Ler<ResultadoAnaliseSofia>(json);
        ValidarResultado(resultado, origem, idAgenteEsperado);
        return resultado;
    }

    /// <summary>Serializa o resultado somente depois de validá-lo; saída inválida nunca é emitida.</summary>
    public static string SerializarResultado(ResultadoAnaliseSofia resultado, SolicitacaoAnaliseSofia origem, string idAgenteEsperado)
    {
        ValidarResultado(resultado, origem, idAgenteEsperado);
        return JsonSerializer.Serialize(resultado, JsonOptions);
    }

    /// <summary>Serializa a solicitação (uso do lado SOFIA e de testes) depois de validá-la.</summary>
    public static string SerializarSolicitacao(SolicitacaoAnaliseSofia solicitacao, LimitesSofia limites)
    {
        ValidarSolicitacao(solicitacao, limites);
        return JsonSerializer.Serialize(solicitacao, JsonOptions);
    }

    public static void ValidarSolicitacao(SolicitacaoAnaliseSofia solicitacao, LimitesSofia limites)
    {
        ArgumentNullException.ThrowIfNull(solicitacao);
        ArgumentNullException.ThrowIfNull(limites);
        ExigirVersao(solicitacao.VersaoContrato);
        ExigirIds(solicitacao.IdExecucao, solicitacao.IdSolicitacao);
        if (solicitacao.Usuario is null)
        {
            throw Falha(CampoObrigatorio, "usuario é obrigatório.");
        }

        ExigirIdentificador(solicitacao.Usuario.Nome, "usuario.nome");
        ExigirTexto(solicitacao.Pergunta, "pergunta");
        if (solicitacao.Pergunta.Length > limites.MaxCaracteresPergunta)
        {
            throw Falha(LimiteExcedido, "pergunta acima do tamanho máximo aceito.");
        }

        if (solicitacao.Documentos is null || solicitacao.Documentos.Length == 0)
        {
            throw Falha(CampoObrigatorio, "documentos deve ter ao menos um item.");
        }

        if (solicitacao.Documentos.Length > limites.MaxDocumentos)
        {
            throw Falha(LimiteExcedido, "Quantidade de documentos acima do máximo aceito.");
        }

        var ids = new HashSet<string>(StringComparer.Ordinal);
        long total = 0;
        foreach (var documento in solicitacao.Documentos)
        {
            if (documento is null)
            {
                throw Falha(CampoObrigatorio, "documentos não aceita item nulo.");
            }

            ExigirIdentificador(documento.IdDocumento, "documentos[].idDocumento");
            ExigirIdentificador(documento.Nome, "documentos[].nome");
            if (documento.Tipo is not null)
            {
                ExigirIdentificador(documento.Tipo, "documentos[].tipo");
            }

            if (string.IsNullOrWhiteSpace(documento.Texto))
            {
                throw Falha(DocumentoVazio, "documentos[].texto não pode ser vazio.");
            }

            if (documento.Texto.Length > limites.MaxCaracteresPorDocumento)
            {
                throw Falha(LimiteExcedido, "Documento acima do tamanho máximo aceito.");
            }

            total += documento.Texto.Length;
            if (!ids.Add(documento.IdDocumento))
            {
                throw Falha(DocumentoDuplicado, "idDocumento repetido na solicitação.");
            }
        }

        if (total > limites.MaxCaracteresTotal)
        {
            throw Falha(LimiteExcedido, "Soma dos documentos acima do máximo aceito.");
        }

        if (solicitacao.Contexto is { } contexto)
        {
            if (contexto.Idioma is not null)
            {
                ExigirIdentificador(contexto.Idioma, "contexto.idioma");
            }

            if (contexto.Instrucoes is { Length: var tamanho } && tamanho > limites.MaxCaracteresPergunta)
            {
                throw Falha(LimiteExcedido, "contexto.instrucoes acima do tamanho máximo aceito.");
            }
        }
    }

    public static void ValidarResultado(ResultadoAnaliseSofia resultado, SolicitacaoAnaliseSofia origem, string idAgenteEsperado)
    {
        ArgumentNullException.ThrowIfNull(resultado);
        ArgumentNullException.ThrowIfNull(origem);
        ArgumentException.ThrowIfNullOrWhiteSpace(idAgenteEsperado);
        ExigirVersao(resultado.VersaoContrato);
        ExigirIds(resultado.IdExecucao, resultado.IdSolicitacao);
        if (resultado.IdExecucao != origem.IdExecucao || resultado.IdSolicitacao != origem.IdSolicitacao)
        {
            throw Falha(CorrelacaoInvalida, "Resultado não corresponde à solicitação recebida.");
        }

        if (resultado.Agente is null)
        {
            throw Falha(CampoObrigatorio, "agente é obrigatório.");
        }

        ExigirIdentificador(resultado.Agente.IdAgente, "agente.idAgente");
        ExigirIdentificador(resultado.Agente.Nome, "agente.nome");
        if (!string.Equals(resultado.Agente.IdAgente, idAgenteEsperado, StringComparison.Ordinal))
        {
            throw Falha(AgenteInvalido, "Resultado de agente diferente do chamado.");
        }

        if (!StatusPermitidos.Contains(resultado.Status, StringComparer.Ordinal))
        {
            throw Falha(StatusInvalido, "status deve ser concluido, parcial ou erro.");
        }

        ExigirTexto(resultado.Analise, "analise");
        if (resultado.Achados is null)
        {
            throw Falha(CampoObrigatorio, "achados é obrigatório (pode ser vazio).");
        }

        var documentos = origem.Documentos.Select(documento => documento.IdDocumento).ToHashSet(StringComparer.Ordinal);
        var achados = new HashSet<string>(StringComparer.Ordinal);
        foreach (var achado in resultado.Achados)
        {
            if (achado is null)
            {
                throw Falha(CampoObrigatorio, "achados não aceita item nulo.");
            }

            ExigirIdentificador(achado.IdAchado, "achados[].idAchado");
            if (!achados.Add(achado.IdAchado))
            {
                throw Falha(AchadoDuplicado, "idAchado repetido no resultado.");
            }

            ExigirTexto(achado.Descricao, "achados[].descricao");
            if (achado.IdDocumentos is null || achado.IdDocumentos.Length == 0)
            {
                throw Falha(CampoObrigatorio, "achados[].idDocumentos deve citar ao menos um documento.");
            }

            if (achado.IdDocumentos.Any(id => id is null || !documentos.Contains(id)))
            {
                throw Falha(DocumentoDesconhecido, "Achado cita documento ausente da solicitação.");
            }

            if (achado.Evidencias is null || achado.Evidencias.Any(string.IsNullOrWhiteSpace))
            {
                throw Falha(CampoObrigatorio, "achados[].evidencias é obrigatório e sem itens vazios.");
            }

            if (achado.Severidade is not null && !SeveridadesPermitidas.Contains(achado.Severidade, StringComparer.Ordinal))
            {
                throw Falha(SeveridadeInvalida, "severidade deve ser baixa, media, alta ou critica.");
            }
        }

        if (resultado.Observacoes is { } observacoes && observacoes.Any(string.IsNullOrWhiteSpace))
        {
            throw Falha(CampoInvalido, "observacoes não aceita itens vazios.");
        }

        // erro: obrigatório em status erro, proibido em concluido, opcional em parcial.
        if (resultado.Erro is { } erro)
        {
            ExigirIdentificador(erro.Codigo, "erro.codigo");
            ExigirTexto(erro.Mensagem, "erro.mensagem");
        }

        if ((resultado.Status == "erro" && resultado.Erro is null) || (resultado.Status == "concluido" && resultado.Erro is not null))
        {
            throw Falha(ErroInconsistente, "erro deve acompanhar status erro e não pode acompanhar concluido.");
        }
    }

    private static T Ler<T>(string json)
    {
        JsonDocument documento;
        try
        {
            documento = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw Falha(JsonInvalido, "Conteúdo não é JSON válido.", ex);
        }

        using (documento)
        {
            var raiz = documento.RootElement;
            if (raiz.ValueKind != JsonValueKind.Object)
            {
                throw Falha(JsonInvalido, "O contrato deve ser um objeto JSON.");
            }

            RejeitarDuplicadas(raiz);
            // A versão é conferida antes do formato: outra versão recebe erro próprio, não "inválido".
            if (!raiz.TryGetProperty("versaoContrato", out var versao))
            {
                throw Falha(CampoObrigatorio, "versaoContrato é obrigatório.");
            }

            if (versao.ValueKind != JsonValueKind.String || versao.GetString() != Versao)
            {
                throw Falha(VersaoNaoSuportada, "Versão de contrato não suportada; esperada 1.0.");
            }

            try
            {
                return raiz.Deserialize<T>(JsonOptions) ?? throw Falha(ContratoInvalido, "Contrato ausente.");
            }
            catch (JsonException ex)
            {
                throw Falha(ContratoInvalido, "Campos obrigatórios ausentes ou com tipo inválido.", ex);
            }
        }
    }

    private static void RejeitarDuplicadas(JsonElement elemento)
    {
        if (elemento.ValueKind == JsonValueKind.Object)
        {
            var nomes = new HashSet<string>(StringComparer.Ordinal);
            foreach (var propriedade in elemento.EnumerateObject())
            {
                if (!nomes.Add(propriedade.Name))
                {
                    throw Falha(JsonInvalido, "Propriedade JSON duplicada.");
                }

                RejeitarDuplicadas(propriedade.Value);
            }
        }
        else if (elemento.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in elemento.EnumerateArray())
            {
                RejeitarDuplicadas(item);
            }
        }
    }

    private static void ExigirVersao(string versao)
    {
        if (versao != Versao)
        {
            throw Falha(VersaoNaoSuportada, "Versão de contrato não suportada; esperada 1.0.");
        }
    }

    private static void ExigirIds(Guid idExecucao, Guid idSolicitacao)
    {
        if (idExecucao == Guid.Empty || idSolicitacao == Guid.Empty)
        {
            throw Falha(IdInvalido, "idExecucao e idSolicitacao devem ser UUIDs não nulos.");
        }
    }

    private static void ExigirTexto(string? valor, string campo)
    {
        if (string.IsNullOrWhiteSpace(valor))
        {
            throw Falha(CampoObrigatorio, $"{campo} é obrigatório.");
        }
    }

    // Identificadores e nomes curtos: sem caracteres de controle e com tamanho finito.
    private static void ExigirIdentificador(string? valor, string campo)
    {
        ExigirTexto(valor, campo);
        if (valor!.Length > MaxCaracteresIdentificador || valor.Any(char.IsControl))
        {
            throw Falha(CampoInvalido, $"{campo} excede o tamanho ou contém caractere de controle.");
        }
    }

    private static SofiaContratoException Falha(string codigo, string mensagem, Exception? interna = null) => new(codigo, mensagem, interna);
}
