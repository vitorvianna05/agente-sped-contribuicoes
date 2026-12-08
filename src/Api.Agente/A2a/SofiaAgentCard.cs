using A2A;

namespace Api.Agente.A2a;

/// <summary>
/// AA007: Agent Card do perfil A2A 0.3.x. Anuncia só o que está implementado: JSON-RPC message/send e tasks/get,
/// sem streaming nem push, skill analisar_documentos e autenticação Bearer com o escopo sofia.a2a.
/// pesquisar_guia fica fora até AA012. Não anuncia validação fiscal completa.
/// </summary>
internal static class SofiaAgentCard
{
    public const string VersaoProtocolo = "0.3.0";
    public const string EsquemaSeguranca = "bearer";

    public static AgentCard Criar(SofiaOptions opcoes) => new()
    {
        Name = opcoes.AgentName!,
        Description = "Agente especializado em EFD-Contribuições (SPED PIS/COFINS): leitura estrutural e validação por catálogo de regras " +
            "dos arquivos enviados como texto pela SOFIA. Não emite parecer de conformidade fiscal.",
        Url = opcoes.PublicUrl!,
        Version = typeof(SofiaAgentCard).Assembly.GetName().Version?.ToString(3) ?? "1.0.0",
        ProtocolVersion = VersaoProtocolo,
        PreferredTransport = AgentTransport.JsonRpc,
        Capabilities = new AgentCapabilities { Streaming = false, PushNotifications = false, StateTransitionHistory = false },
        SecuritySchemes = new Dictionary<string, SecurityScheme>
        {
            [EsquemaSeguranca] = new HttpAuthSecurityScheme("bearer", "JWT", $"JWT com audience da Api.Agente e escopo {SofiaOptions.Permissao}.")
        },
        Security = [new Dictionary<string, string[]> { [EsquemaSeguranca] = [SofiaOptions.Permissao] }],
        DefaultInputModes = ["text"],
        DefaultOutputModes = ["text"],
        Skills =
        [
            new AgentSkill
            {
                Id = SofiaAgente.Skill,
                Name = "Análise de arquivos EFD-Contribuições",
                Description = "Recebe SolicitacaoAnaliseSofia 1.0 (JSON em TextPart) com o texto integral de arquivos EFD-Contribuições e devolve " +
                    "ResultadoAnaliseSofia 1.0 em Artifact: ocorrências estruturais e de regras por documento, sem conclusão fiscal.",
                Tags = ["infis", "sofia", "sped", "efd-contribuicoes"],
                InputModes = ["text"],
                OutputModes = ["text"]
            }
        ]
    };
}
