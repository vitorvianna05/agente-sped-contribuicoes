using Api.Agente.Contracts;

namespace Api.Agente.Analise;

/// <summary>
/// Explicações determinísticas por código de erro (origem "system"). Base para a IA e resposta quando a IA não
/// pode ou não deve ser usada. Código desconhecido recebe a explicação genérica, sem expor detalhes internos.
/// </summary>
internal static class CatalogoErros
{
    private sealed record Entrada(string Resumo, string Causa, string Impacto, string[] Passos);

    private static readonly Entrada Generica = new("A operação não pôde ser concluída.", "Falha não classificada no processamento.",
        "Nenhum resultado foi produzido para esta execução.", ["Tente novamente mais tarde.", "Se persistir, informe o correlationId ao suporte."]);

    private static readonly Dictionary<string, Entrada> Entradas = new(StringComparer.Ordinal)
    {
        // Arquivo e leiaute
        ["STRUCTURAL_FAILURE"] = new("O arquivo tem erros estruturais que impedem as demais validações.",
            "Linhas sem CRLF, delimitadores '|' ausentes, registros 0000/9999 fora do lugar, COD_VER ou período ilegíveis.",
            "As regras de blocos, campos, cadastros e apuração não foram executadas.",
            ["Corrija as ocorrências estruturais listadas em findings (linha e registro).", "Gere o arquivo novamente pelo sistema de origem, em ISO-8859-1 com CRLF.", "Envie o arquivo corrigido."]),
        ["LAYOUT_NOT_SUPPORTED"] = new("O leiaute ou o período do arquivo não tem perfil configurado.",
            "COD_VER e período (DT_INI/DT_FIN) não correspondem a um único perfil de leiaute aprovado entre 2020 e 2026.",
            "Nenhuma regra dependente do leiaute foi executada.",
            ["Confira COD_VER e o período no registro 0000.", "Verifique se o leiaute e o período fazem parte do escopo suportado.", "Solicite o cadastro do perfil de leiaute, se aplicável."]),
        ["SPED_FILE_EMPTY"] = new("O arquivo enviado está vazio.", "O corpo da requisição não tinha bytes.", "Nada foi analisado.",
            ["Selecione o arquivo SPED original.", "Envie-o como corpo bruto (application/octet-stream ou text/plain; charset=iso-8859-1)."]),
        ["SPED_FILE_TOO_LARGE"] = new("O arquivo excede o tamanho máximo aceito.", "O total de bytes ultrapassou o limite configurado.", "A leitura foi interrompida; nada foi analisado.",
            ["Verifique se o arquivo correto foi enviado.", "Divida a escrituração por período, se possível, ou solicite revisão do limite."]),
        ["SPED_LINE_TOO_LONG"] = new("Uma linha do arquivo excede o tamanho máximo.", "Linha sem quebra (CRLF) ou registro muito extenso.", "A leitura foi interrompida na linha indicada.",
            ["Abra o arquivo e confira as quebras de linha perto da linha indicada.", "Gere o arquivo novamente com CRLF ao fim de cada registro."]),
        ["SPED_RECORD_LIMIT_EXCEEDED"] = new("O arquivo tem mais registros do que o limite configurado.", "Quantidade de registros acima do limite técnico.", "A leitura foi interrompida.",
            ["Confirme se o arquivo é o esperado.", "Solicite revisão do limite de registros, se necessário."]),
        ["SPED_FIELD_LIMIT_EXCEEDED"] = new("Um registro tem mais campos do que o limite configurado.", "Delimitadores '|' a mais na linha indicada.", "A leitura foi interrompida.",
            ["Confira a linha indicada e remova delimitadores extras.", "Gere o arquivo novamente pelo sistema de origem."]),
        ["SPED_ISSUE_LIMIT_EXCEEDED"] = new("O arquivo tem ocorrências estruturais demais para continuar.", "Muitas linhas fora do formato (CRLF, delimitadores, caracteres).", "A leitura foi interrompida.",
            ["Verifique a codificação (ISO-8859-1) e as quebras de linha (CRLF).", "Gere o arquivo novamente pelo sistema de origem."]),
        ["SPED_ENCODING_NOT_SUPPORTED"] = new("A codificação do arquivo não é aceita.", "Arquivo com BOM ou codificação diferente de ISO-8859-1.", "Nada foi analisado.",
            ["Salve o arquivo em ISO-8859-1 (Latin-1), sem BOM.", "Envie com Content-Type text/plain; charset=iso-8859-1 ou application/octet-stream."]),
        ["SPED_TEXT_NOT_LATIN1"] = new("O texto do documento tem caracteres que não existem em ISO-8859-1.",
            "O texto recebido da SOFIA não é representável na codificação do SPED (BOM, emoji ou caractere de outro alfabeto).", "O documento não foi analisado.",
            ["Envie o texto extraído do arquivo original sem conversão nem substituição de caracteres."]),
        ["ENCODING_NOT_SUPPORTED"] = new("O charset informado não é aceito.", "O Content-Type declarou um charset diferente de ISO-8859-1.", "Nada foi analisado.",
            ["Envie com charset=iso-8859-1 ou como application/octet-stream."]),
        ["REQUEST_TOO_LARGE"] = new("A requisição excede o tamanho máximo aceito.", "O corpo ultrapassou Limits:MaxRequestBytes.", "A requisição foi recusada antes da análise.",
            ["Confirme se o arquivo correto foi enviado.", "Solicite revisão do limite, se necessário."]),
        ["REQUEST_REJECTED"] = new("A requisição foi recusada.", "Rota, método ou tipo de conteúdo não aceitos pelo endpoint.", "Nada foi processado.",
            ["Confira a rota, o método HTTP e o Content-Type na documentação (Swagger).", "Análise: corpo bruto do arquivo; pesquisa: JSON com 'pergunta'."]),
        // Pesquisa
        ["QUESTION_INVALID"] = new("A pergunta está vazia ou longa demais.", "O campo 'pergunta' está ausente, vazio ou acima do limite configurado.", "A base de conhecimento não foi consultada.",
            ["Envie uma pergunta objetiva no campo 'pergunta'.", "Reduza o texto, se necessário."]),
        ["CONTEXT_REQUIRED"] = new("Falta o contexto documental da pesquisa.", "Apenas um entre tipoDocumento e versaoLayout foi informado, ou não há padrão configurado.", "A base de conhecimento não foi consultada.",
            ["Informe tipoDocumento e versaoLayout juntos (ex.: EFD-Contribuicoes e 1.35), ou nenhum dos dois para usar o padrão."]),
        ["NO_EVIDENCE"] = new("Não foram encontrados trechos do guia que respondam à pergunta.", "A busca não encontrou conteúdo elegível para o contexto informado, ou os trechos não bastavam.",
            "Nenhuma resposta foi gerada, para não afirmar algo sem fundamento no guia.",
            ["Reformule a pergunta com termos do guia (registro, campo, bloco).", "Confira se tipoDocumento e versaoLayout correspondem a um documento ingerido."]),
        ["ANSWER_INVALID"] = new("A resposta gerada não passou na validação.", "O modelo citou trechos que não foram recuperados ou devolveu formato inválido.", "Nenhuma resposta foi entregue.",
            ["Tente novamente.", "Reformule a pergunta de forma mais específica."]),
        ["KNOWLEDGE_UNAVAILABLE"] = new("A base de conhecimento está indisponível.", "A Api.RAG não respondeu ou recusou a conexão.", "A pesquisa não foi realizada.",
            ["Tente novamente em alguns minutos.", "Se persistir, verifique a disponibilidade da Api.RAG."]),
        ["KNOWLEDGE_TIMEOUT"] = new("A base de conhecimento demorou demais para responder.", "Tempo limite da chamada à Api.RAG excedido (o serviço pode estar acordando).", "A pesquisa não foi concluída.",
            ["Tente novamente em alguns instantes."]),
        ["KNOWLEDGE_REMOTE_FAILURE"] = new("A base de conhecimento falhou ao processar a busca.", "A Api.RAG devolveu falha técnica (por exemplo, indisponibilidade do serviço de embeddings).", "A pesquisa não foi concluída.",
            ["Tente novamente mais tarde.", "Se persistir, informe o correlationId ao suporte."]),
        ["KNOWLEDGE_ACCESS_DENIED"] = new("A Api.Agente não está autorizada na base de conhecimento.", "Token de serviço ausente, expirado ou sem permissão knowledge.read.", "A pesquisa não foi realizada.",
            ["Renove o token de serviço (KnowledgeMcp:BearerToken) com o escopo knowledge.read."]),
        ["KNOWLEDGE_RESPONSE_INVALID"] = new("A base de conhecimento devolveu uma resposta inválida.", "Resposta fora do contrato MCP ou referência diferente da solicitada.", "Os trechos não foram usados.",
            ["Tente novamente.", "Se persistir, verifique a compatibilidade de versões entre Api.Agente e Api.RAG."]),
        ["KNOWLEDGE_REFERENCE_INVALID"] = new("Uma referência recuperada não pôde ser confirmada.", "O trecho resolvido diverge do recuperado ou não está mais ativo.", "Os trechos não foram usados.",
            ["Tente novamente; o documento pode ter sido atualizado."]),
        ["KNOWLEDGE_CONTEXT_INVALID"] = new("O contexto documental não corresponde aos trechos encontrados.", "Tipo/versão do documento diferente do solicitado, ou contexto recusado pela base.", "Os trechos não foram usados.",
            ["Confira tipoDocumento e versaoLayout."]),
        ["KNOWLEDGE_CONTEXT_REQUIRED"] = new("A base de conhecimento exige o contexto documental.", "Tipo de documento ou versão de leiaute ausente na chamada à base.", "A pesquisa não foi realizada.",
            ["Informe tipoDocumento e versaoLayout na pesquisa."]),
        ["KNOWLEDGE_RESPONSE_TOO_LARGE"] = new("A resposta da base de conhecimento excedeu o tamanho aceito.", "Trechos acima do limite KnowledgeMcp:MaxResponseBytes.", "Os trechos não foram usados.",
            ["Reformule a pergunta de forma mais específica."]),
        ["KNOWLEDGE_SCHEMA_INCOMPATIBLE"] = new("A base de conhecimento publica um contrato incompatível.", "As tools MCP não correspondem ao contrato 1.0 esperado.", "A pesquisa não foi realizada.",
            ["Verifique as versões da Api.RAG e da Api.Agente."]),
        // IA, auditoria e infraestrutura (sempre explicados pelo sistema)
        ["LLM_NOT_CONFIGURED"] = new("O modelo de IA não está configurado.", "Chave ou configuração do gerador ausente.", "Resumo, resposta e explicações por IA ficam indisponíveis.",
            ["Configure Llm:ApiKey e os limites do gerador."]),
        ["LLM_UNAVAILABLE"] = new("O modelo de IA está indisponível.", "O provedor recusou ou falhou a chamada.", "A parte gerada por IA não foi produzida.",
            ["Tente novamente mais tarde."]),
        ["LLM_TIMEOUT"] = new("O modelo de IA demorou demais para responder.", "Tempo limite do gerador excedido.", "A parte gerada por IA não foi produzida.",
            ["Tente novamente em alguns instantes."]),
        ["LLM_REFUSED"] = new("O modelo de IA recusou a solicitação.", "O provedor recusou gerar a resposta para o conteúdo enviado.", "A parte gerada por IA não foi produzida.",
            ["Reformule a solicitação."]),
        ["LLM_INCOMPLETE"] = new("O modelo de IA devolveu resposta incompleta.", "Limite de tokens de saída atingido.", "A parte gerada por IA não foi produzida.",
            ["Tente novamente; se persistir, revise Llm:MaxOutputTokens."]),
        ["LLM_CONTEXT_TOO_LARGE"] = new("O conteúdo enviado ao modelo excede o limite.", "Dados acima de Llm:MaxContextCharacters.", "A parte gerada por IA não foi produzida.",
            ["Reduza a pergunta ou o volume de ocorrências enviadas ao modelo."]),
        ["LLM_OUTPUT_INVALID"] = new("A saída do modelo não passou na validação.", "Formato inválido ou citações inexistentes.", "A parte gerada por IA não foi produzida.",
            ["Tente novamente."]),
        ["AUDIT_NOT_CONFIGURED"] = new("A auditoria da execução não está configurada.", "Falta conexão ou política de dados (AgentData).", "Nenhuma análise ou pesquisa é executada sem auditoria.",
            ["Configure AgentData:ConnectionString, PolicyVersion, ApprovalReference e prazos de retenção.", "Aplique as migrações com --migrate-agent."]),
        ["AUDIT_UNAVAILABLE"] = new("O banco de auditoria está indisponível.", "Falha de conexão com o PostgreSQL da Api.Agente.", "A execução não foi registrada nem concluída.",
            ["Tente novamente mais tarde.", "Verifique a conexão AgentData:ConnectionString."]),
        ["EXECUTION_NOT_FOUND"] = new("A execução não foi encontrada.", "O identificador não existe, expirou, é de outro tipo ou pertence a outro usuário/organização.", "Nada foi retornado.",
            ["Confira o executionId e use o endpoint de consumo do mesmo tipo (análise ou pesquisa)."]),
        ["EXECUTION_NOT_AVAILABLE"] = new("A execução já foi encerrada.", "Tentativa de concluir ou registrar consumo em execução que não está mais em andamento.", "Nenhum novo registro foi feito.",
            ["Inicie uma nova análise ou pesquisa."]),
        ["OPERATION_TIMEOUT"] = new("A operação excedeu o tempo máximo.", "O processamento ultrapassou Limits:TimeoutSeconds.", "A execução foi interrompida.",
            ["Tente novamente.", "Para pesquisas, a primeira chamada pode ser lenta enquanto os serviços acordam."]),
        ["DEPENDENCY_UNAVAILABLE"] = new("Uma dependência do serviço está indisponível.", "Falha técnica em banco, rede ou serviço externo.", "A operação não foi concluída.",
            ["Tente novamente mais tarde.", "Se persistir, informe o correlationId ao suporte."]),
        ["PARSER_NOT_CONFIGURED"] = new("O leitor de arquivos não está configurado.", "Limites SpedParser ausentes ou inválidos.", "Nenhum arquivo pode ser analisado.",
            ["Configure SpedParser:MaxLineBytes, MaxRecords, MaxFieldsPerRecord e MaxIssues."]),
        ["IDENTITY_REQUIRED"] = new("A identidade do solicitante não foi reconhecida.", "Token sem subject (sub).", "Nada foi processado.",
            ["Use um token com o claim sub."])
    };

    /// <summary>
    /// Códigos explicados só pelo sistema: desconhecidos (nunca vão ao modelo), falhas da própria IA/auditoria/infra,
    /// ou quando a constitution proíbe o LLM (sem evidência).
    /// </summary>
    public static bool SomenteSistema(string codigo) => !Entradas.ContainsKey(codigo) ||
        codigo.StartsWith("LLM_", StringComparison.Ordinal) || codigo.StartsWith("AUDIT_", StringComparison.Ordinal) ||
        codigo is "ANSWER_INVALID" or "NO_EVIDENCE" or "OPERATION_TIMEOUT" or "DEPENDENCY_UNAVAILABLE" or "PARSER_NOT_CONFIGURED" or "IDENTITY_REQUIRED" or "EXECUTION_NOT_FOUND" or "EXECUTION_NOT_AVAILABLE";

    public static bool Conhece(string codigo) => Entradas.ContainsKey(codigo);

    public static ErrorExplanation Explicar(string codigo)
    {
        var entrada = Entradas.GetValueOrDefault(codigo) ?? Generica;
        return new(codigo, entrada.Resumo, entrada.Causa, entrada.Impacto, entrada.Passos, ErrorExplanation.OrigemSistema);
    }
}
