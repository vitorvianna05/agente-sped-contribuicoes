# Tasks — integração SOFIA/A2A

Data: 2026-11-10 (AA011 em 2026-11-12; AA002–AA008 em 2026-12-08). Pendentes: AA001, AA009, AA010 e AA012. Prefixo AA evita colisão com
AG e tasks da RAG. Código será somente na Api.Agente/testes; cliente SOFIA pertence ao
responsável da orquestradora, sem autorização implícita de editar seu repositório.

- [X] AA011 Preparar a borda HTTP da Api.Agente para a SOFIA (skill sofia-cors-rest-a2a): política CORS `SofiaBrowser` opcional por `Cors:AllowedOrigins` (vazia por padrão, só controllers, sem credenciais), validação de origens, `Vary: Origin`, TLS via proxy confiável (`Transport:TrustedProxies/TrustedNetworks`) sem abrir HTTP direto; testes de preflight permitido/negado, chamada sem Origin com 401/403, cabeçalho encaminhado confiável/não confiável e validação de configuração. Arquivos: src/Api.Agente/Program.cs, src/Api.Agente/Infrastructure/AgenteOptions.cs, tests/Api.Agente.Tests/Integration/CorsTransportTests.cs, adrs/0002-borda-http-cors-proxy.md. Depende: nenhuma. Rastreio: FR-SO-007/011; SC-SO-005/006. Pendente em AA001/AA009: origens reais (se houver frontend), proxy/rede e teste de DNS/porta a partir do contêiner da SOFIA.
- [ ] AA001 Consolidar parâmetros de interoperabilidade com SOFIA: versão 1.0/perfil A2A 0.3.x JSON-RPC já documentados, idAgente/URLs/segurança, origens de navegador (se houver) e proxy/rede de TLS, preservação de texto SPED, referências RAG, limites e retenção; registrar decisões externas pendentes. Arquivo: validation/integration-agreement.md. Depende: nenhuma. Rastreio: FR-SO-001/004/007/010.
- [X] AA002 Derivar DTOs e schemas SOFIA estritos com nomes portugueses, validar entrada/saída, IDs e achados/documentos; round-trip dos exemplos e distinguir versão do protocolo. Arquivos: src/Api.Agente/A2a/Contracts/, tests/Api.Agente.Tests/Contracts/SofiaContractTests.cs. Depende: AA001. Rastreio: FR-SO-003/004/006.
- [X] AA003 Implementar porta/adaptação de texto SPED preservando CRLF/campos/acentos, sem encoder com replacement; separar hash do texto/hash original desconhecido e origem sofia_text. Arquivos: src/Api.Agente/Validacao/, tests/Api.Agente.Tests/Unit/SofiaSpedTextTests.cs. Depende: AA002 e leitor estrutural da Feature 002. Rastreio: FR-SO-005; SC-SO-002.
- [X] AA004 Implementar identidade/contexto autorizado, limites, idempotência com digest e Task store/leases/cancelamento próprios, com política aprovada antes da persistência real. Arquivos: src/Api.Agente/A2a/, src/Api.Agente/Infrastructure/, tests/Api.Agente.Tests/Integration/SofiaTaskTests.cs. Depende: AA002; dados reais exigem políticas de AG001/AG011 e AA001. Rastreio: FR-SO-004/007/008/010.
- [X] AA005 Implementar adaptador A2A 0.3.x JSON-RPC message/send, tasks/get e cancelamento pactuado; inspecionar SDK .NET antes de escolher APIs; validar Task/Artifact, falhas e versão, sem REST disfarçado. Arquivos: src/Api.Agente/A2a/, tests/Api.Agente.Tests/Contracts/A2aProtocolTests.cs. Depende: AA003, AA004. Rastreio: FR-SO-003/006/008/009.
- [X] AA006 Conectar `analisar_documentos` ao caso de uso de análise de arquivo (AG020/AG021) e mapear ocorrências → `achados` e resumo → `analise`, preservando IDs; não chamar HTTP local nem permitir ao LLM atribuir metadados. Fixtures podem usar porta dublê parcial; aceite real exige AG001/AG014 e gates. Arquivos: src/Api.Agente/Analise/, src/Api.Agente/A2a/, tests/Api.Agente.Tests/Integration/SofiaAnalysisTests.cs. Depende: AA005. Rastreio: FR-SO-005/006/009.
- [ ] AA012 Skill `pesquisar_guia`: acordar com a SOFIA a forma da requisição sem documento (v1 exige `documentos` não vazio) e das citações; depois conectar ao caso de uso de pesquisa (AG022), com testes. Arquivos: src/Api.Agente/A2a/, tests/Api.Agente.Tests/Integration/SofiaPesquisaTests.cs. Depende: AA001, AA005, AG022. Rastreio: FR-SO-012.
- [X] AA007 Publicar Agent Card com identidade/url/security/capabilities/skills (`analisar_documentos`; `pesquisar_guia` só após AA012) efetivamente implementados; validar descoberta/whitelist e disponibilidade, sem anunciar validação fiscal completa antes do aceite. Arquivos: src/Api.Agente/A2a/, tests/Api.Agente.Tests/Contracts/AgentCardTests.cs. Depende: AA006, AA001. Rastreio: FR-SO-001/002/007.
- [X] AA008 Executar cliente SOFIA simulado em processo separado: dois documentos, IDs corretos, Tasks pendentes/Artifact, replay/conflito, falha MCP/LLM, timeout/cancelamento, injeção, autorização e isolamento; outro agente simulado mantém sucesso independente. Arquivo: tests/Api.Agente.Tests/Integration/SofiaInteroperabilityTests.cs. Depende: AA007. Rastreio: SC-SO-001–005.
- [ ] AA009 Validar em ambiente autorizado com o responsável da SOFIA o registry/cliente e contrato real, TLS/audiences/contextos, conteúdo e logs; registrar evidências sanitizadas e gates sem editar a SOFIA implicitamente. Arquivo: validation/interoperability.md. Depende: AA008, AA001 e gates de ambiente/dados aplicáveis. Rastreio: FR-SO-001–010; SC-SO-001–005.
- [ ] AA010 Consolidar rastreabilidade/DoD e guia de execução/capacidades reais; não concluir análise fiscal com backend parcial ou teste sintético. Arquivos: validation/traceability.md, quickstart.md. Depende: AA009 e aceite da capacidade anunciada na Feature 002. Rastreio: SC-SO-001–005.

## Histórico — contrato SOFIA executável (2026-12-08)

AA002 concluída com a skill sofia-a2a-contrato. DTOs em `src/Api.Agente/A2a/Contracts/`
(`SolicitacaoAnaliseSofia`, `ResultadoAnaliseSofia`) e `SofiaContrato`, que lê, valida e
serializa com códigos estáveis (`VERSAO_NAO_SUPORTADA`, `LIMITE_EXCEDIDO`, `CORRELACAO_INVALIDA`,
`AGENTE_INVALIDO`, `DOCUMENTO_DESCONHECIDO`...). Schemas JSON em `contracts/`. Resultado só é
serializado depois de validado contra a solicitação e o idAgente esperado. Campos desconhecidos
são tolerados (evolução compatível da v1); propriedades duplicadas são rejeitadas. Os valores dos
`LimitesSofia` ficam para AA001/AA004 (configuração). `SofiaContractTests` usa os próprios
exemplos e schemas da feature: 58 testes aprovados. Suíte Api.Agente: 332 testes, 32 falhas
ambientais (Docker e servidor MCP sintético), as mesmas da base sem esta mudança.

## Histórico — servidor A2A (2026-12-08)

AA003–AA008 concluídas com a skill sofia-a2a-implementacao e o SDK `A2A.AspNetCore` 0.3.4-preview
([ADR 0003](adrs/0003-servidor-a2a-sdk.md)). Código em `src/Api.Agente/A2a/` e
`src/Api.Agente/Validacao/SofiaSpedText.cs`; ligado por `Sofia:Enabled` (desligado nos exemplos).

- AA003: texto → ISO-8859-1 estrito no mesmo `SpedParser` do upload; mesmas linhas, CRLF e hash do
  texto; fora do Latin-1 → `SPED_TEXT_NOT_LATIN1` com a linha.
- AA004: escopo `sofia.a2a`, limites `Sofia:*`, idempotência por principal + idSolicitacao + digest,
  Task store em memória com dono e limite. Persistência durável depende de AA001/AG011.
- AA005: `message/send`, `tasks/get` e `tasks/cancel`; guarda responde `-32004` a streaming, push e
  continuação; contrato inválido → `InvalidParams` com código estável; falha técnica → Task `failed`.
- AA006: análise de arquivo por documento → `ResultadoAnaliseSofia` (achados, contagens, limitações);
  severidade nula até acordo.
- AA007: card público com JSON-RPC, protocolo 0.3.0, Bearer `sofia.a2a` e só `analisar_documentos`.
- AA008: SOFIA simulada em outro processo (`--sofia-client`) com o cliente oficial: dois agentes reais
  + um fora do ar, whitelist do card, credencial sem escopo e replay idempotente.

Testes: `SofiaA2aTests` (19), `SofiaAdaptacaoTests` (16), `SofiaInteroperabilityTests` (2). Ajuste em
`ChildProcessEnvironment`: o filtro de ambiente dos processos filhos diferenciava maiúsculas e, no
Windows, removia `Path`/`SystemRoot` (erro Winsock 10106); corrigiu 23 falhas de `KnowledgeClientTests`
e jornadas. Suíte Api.Agente: 369 testes, 9 falhas, todas por Docker indisponível nesta máquina.
Pendentes: AA001 (valores reais de idAgente/URL/limites), AA009 (validação com a SOFIA), AA010, AA012.
