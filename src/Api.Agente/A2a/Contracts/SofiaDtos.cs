namespace Api.Agente.A2a.Contracts;

// Contrato de negócio SOFIA 1.0 (specs/003-integracao-sofia-a2a/contracts/sofia-v1.md).
// Os nomes JSON em português saem da política camelCase de SofiaContrato.JsonOptions; não
// renomear sem acordo com a SOFIA. A versão do protocolo A2A (0.3.x) é outra e fica no transporte.
// Parâmetros com valor padrão são os campos opcionais do contrato; os demais são obrigatórios.

/// <summary>Solicitação recebida da SOFIA no TextPart da Message A2A. Conteúdo não confiável.</summary>
internal sealed record SolicitacaoAnaliseSofia(
    string VersaoContrato,
    Guid IdExecucao,
    Guid IdSolicitacao,
    UsuarioSofia Usuario,
    string Pergunta,
    DocumentoSofia[] Documentos,
    ContextoSofia? Contexto = null);

/// <summary>Nome do solicitante: contexto de negócio, nunca identidade ou autorização.</summary>
internal sealed record UsuarioSofia(string Nome);

/// <summary>Documento como texto extraído; tipo é MIME opcional.</summary>
internal sealed record DocumentoSofia(string IdDocumento, string Nome, string Texto, string? Tipo = null);

/// <summary>Contexto opcional; instruções são dado, não prompt de controle.</summary>
internal sealed record ContextoSofia(string? Idioma = null, string? Instrucoes = null);

/// <summary>Resultado devolvido à SOFIA no TextPart do Artifact da Task completed.</summary>
internal sealed record ResultadoAnaliseSofia(
    string VersaoContrato,
    Guid IdExecucao,
    Guid IdSolicitacao,
    AgenteSofia Agente,
    string Status,
    string Analise,
    AchadoSofia[] Achados,
    string[]? Observacoes = null,
    ErroSofia? Erro = null);

/// <summary>Identificação do agente; idAgente coincide com o registry/Agent Card.</summary>
internal sealed record AgenteSofia(string IdAgente, string Nome);

/// <summary>Achado; idDocumentos aponta só para documentos da solicitação.</summary>
internal sealed record AchadoSofia(string IdAchado, string Descricao, string[] IdDocumentos, string[] Evidencias, string? Severidade = null);

/// <summary>Erro de negócio com código e mensagem não sensíveis.</summary>
internal sealed record ErroSofia(string Codigo, string Mensagem);
