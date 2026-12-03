# Tasks — análise de arquivo SPED e pesquisa de conhecimento

Revisão: 2026-12-02 (reescrita após a ADR 0005). Prefixo AG. Caminhos `src/`/`tests/` relativos à
raiz; `validation/`/`evaluation/` relativos a esta feature. Histórico detalhado das entregas
anteriores: Git e `validation/*.md`.

## Concluídas e reaproveitadas

- [X] AG002 Projeto Api.Agente/testes, organização e configuração externa.
- [X] AG003 Contratos de entrada e estados técnicos separados do JSON do LLM.
- [X] AG004 JWT, permissões, limites, cancelamento, execução/correlação do sistema, modo loopback.
- [X] AG007/AG008 Cliente MCP (`IConhecimentoClient`/`ConhecimentoMcpClient`) com validação de schema/referência — usado pela pesquisa.
- [X] AG009/AG010 Infra de LLM: SDK OpenAI, Structured Outputs, retentativas finitas, validação de JSON e citações — reaproveitada por resumo e resposta; `parecer-v1` é substituído (AG021/AG022).
- [X] AG013 Jornada Api.Agente → Api.RAG real (`RealRagServer`) — base dos testes da pesquisa (AG025).
- [X] AG015 Swagger em Development — atualizado em AG024.
- [X] Leitor estrutural (`ISpedParser`/`SpedParser`), perfil `LayoutPolicy`, ledger PostgreSQL com custo estimado (ADR 0004), borda HTTP (feature 003, AA011).

## Supersedidas pela ADR 0005

- AG005/AG006 (identificação e validadores aprovados) → AG016–AG019 (catálogo e motor de regras).
- AG012 (orquestração validação → MCP → parecer) → AG020 (análise) e AG022 (pesquisa).

## Abertas — insumos e aceite

- [ ] AG001 Aprovação fiscal do catálogo (contracts/catalogo-regras.md), tabela oficial COD_VER/vigências e política de dados real (arquivos, consumo, retenção). Arquivos: `validation/supported-layouts.md`, `validation/data-policy.md`. Rastreio: FR-AN-003, FR-OP-002.
- [ ] AG011 Consumo/auditoria com política e conexão reais aprovadas (implementação técnica pronta; ver AG023). Rastreio: FR-OP-001/002.
- [ ] AG014 Corpus/rubrica e avaliação oficial do resumo e das respostas; custo/latência medidos. Arquivos: `evaluation/`. Depende: AG021, AG022, AG001. Rastreio: SC-AN-003, SC-PQ-001.

## Novas — análise de arquivo

- [X] AG016 Esquema de leiaute 006 em JSON versionado (registros do escopo inicial: nível, pai, campos com tipo/tamanho/decimais/obrigatoriedade/domínio) com loader validado no startup; confirmar páginas do guia para cada registro e atualizar o catálogo. Arquivos: `src/Api.Agente/Validacao/Leiaute/efd-contribuicoes-006.json`, `src/Api.Agente/Validacao/Leiaute/EsquemaLeiaute.cs`, `tests/Api.Agente.Tests/Unit/EsquemaLeiauteTests.cs`. Depende: nenhuma. Rastreio: FR-AN-003; P1.
- [X] AG017 Domínio e motor de regras: `Regra`, `Ocorrencia`, `Severidade`, `Categoria`, `IRegraValidacao`, `MotorDeRegras` (ordem por dependência, ativação `Validacao:Regras:<codigo>:Ativa`, `Validacao:MaxOcorrencias` com truncamento, regras não realizadas com motivo). Arquivos: `src/Api.Agente/Domain/Validacao/`, `src/Api.Agente/Validacao/MotorDeRegras.cs`, `tests/Api.Agente.Tests/Unit/MotorDeRegrasTests.cs`. Depende: AG016. Rastreio: FR-AN-003/004; P2.
- [X] AG018 Regras ARQ, BLC, TOT, CMP e 0000 do catálogo, migrando os códigos atuais conforme a tabela de transição; um caso válido e um inválido por regra. Arquivos: `src/Api.Agente/Validacao/Regras/Estrutura/`, `tests/Api.Agente.Tests/Unit/Regras/EstruturaTests.cs`. Depende: AG017. Rastreio: FR-AN-002/003; SC-AN-001.
- [X] AG019 Regras CAD, DOC, APU e CRZ com aritmética `decimal` e tolerância explícita; variantes do arquivo de exemplo com um erro cada; o exemplo íntegro gera zero `erro`. Arquivos: `src/Api.Agente/Validacao/Regras/Negocio/`, `tests/Api.Agente.Tests/Unit/Regras/NegocioTests.cs`, `tests/Api.Agente.Tests/Fixtures/Sped/`. Depende: AG018. Rastreio: FR-AN-003; SC-AN-001.
- [X] AG020 `AnaliseArquivoService` e `POST /api/v1/analises` contrato 2.0 sem MCP; remover `SpedReadingController`, `AnaliseSpedService`, `KnowledgeQuery`, `parecer-v1`, `parecer.schema.json` e `ParecerValidator`; status completed/partial/failed/unsupported. Arquivos: `src/Api.Agente/Analise/AnaliseArquivoService.cs`, `src/Api.Agente/Controllers/AnalisesController.cs`, `src/Api.Agente/Contracts/AnaliseResult.cs`, `tests/Api.Agente.Tests/Contracts/AnaliseContractTests.cs`. Depende: AG017, AG018. Rastreio: FR-AN-001/002/004, FR-OP-003.
- [X] AG021 Resumo por LLM: gerador genérico `IGeradorLlm`/`OpenAiGeradorLlm` com prompt `resumo-v1`, `resumo.schema.json`, `ResumoValidator` (só regras/linhas existentes), mascaramento de identificação, `MeasuredLlm` generalizado; falha devolve resultado inalterado com `SUMMARY_UNAVAILABLE`. Arquivos: `src/Api.Agente/Llm/`, `tests/Api.Agente.Tests/Unit/ResumoTests.cs`. Depende: AG020. Rastreio: FR-AN-005; SC-AN-002/003.

## Novas — pesquisa de conhecimento

- [X] AG022 `PesquisaService` e `POST /api/v1/pesquisas` contrato 1.0: validação da pergunta, contexto padrão `Pesquisa:*`, busca e resolução MCP (reuso), `IGeradorLlm` com prompt `resposta-v1`, `resposta.schema.json`, `RespostaValidator`; sem evidência não chama o LLM. Arquivos: `src/Api.Agente/Pesquisa/`, `src/Api.Agente/Controllers/PesquisasController.cs`, `src/Api.Agente/Llm/`, `tests/Api.Agente.Tests/Unit/PesquisaTests.cs`, `tests/Api.Agente.Tests/Contracts/PesquisaContractTests.cs`. Depende: AG008, AG010. Rastreio: FR-PQ-001–004; SC-PQ-002.

## Novas — operação e entrega

- [X] AG023 Ledger: migração `0003_operation_type` (`analise`/`pesquisa`), `GET /api/v1/pesquisas/{id}/consumo`, escopo `analysis.search` na autorização e nos exemplos de configuração. Arquivos: `src/Api.Agente/Infrastructure/Persistence/`, `src/Api.Agente/Infrastructure/Security/AnalysisAuthorization.cs`, `tests/Api.Agente.Tests/Integration/ConsumptionTests.cs`. Depende: AG020, AG022. Rastreio: FR-OP-001/002.
- [X] AG024 Swagger, quickstart, `development-configuration.md` e `deploy/*.env.example` atualizados para os dois endpoints; leitura removida. Arquivos: `src/Api.Agente/Infrastructure/OpenApi/`, `tests/Api.Agente.Tests/Integration/SwaggerTests.cs`, `quickstart.md`. Depende: AG020–AG023. Rastreio: FR-AN-001, FR-PQ-001.
- [X] AG025 Jornadas: análise com MCP indisponível (sem efeito); pesquisa contra a Api.RAG real (`RealRagServer`): answered, no_evidence, falha de embeddings, token recusado, citação inventada pelo gerador; consumo isolado por dono. Arquivos: `tests/Api.Agente.Tests/Integration/AnaliseJourneyTests.cs`, `tests/Api.Agente.Tests/Integration/PesquisaJourneyTests.cs`, `validation/dois-endpoints.md`. Depende: AG020–AG023. Rastreio: SC-AN-002, SC-PQ-002, SC-OP-001.
- [X] AG027 Explicação estruturada de erros (ADR 0006): `ErrorExplanation` (`code`, `summary`, `probableCause`, `impact`, `steps`, `origin`) no envelope da análise 2.1 (failed/unsupported), da pesquisa 1.1 (fora de answered) e nos ProblemDetails 1.1 de chamadores autenticados; prompt `erro-v1` + `erro.schema.json` medidos no ledger (`EnsureStartedAsync` para exceções antes do caso de uso); catálogo determinístico `CatalogoErros` como fallback e para códigos só do sistema; `ExplicacaoErro:UsarIa/MaxOcorrencias`. Arquivos: `src/Api.Agente/Analise/{CatalogoErros,ExplicadorErros}.cs`, `src/Api.Agente/Contracts/ExplicacaoErro.cs`, `src/Api.Agente/Llm/`, `src/Api.Agente/Program.cs`, `tests/Api.Agente.Tests/Unit/CatalogoErrosTests.cs`. Depende: AG020–AG023. Rastreio: FR-OP-003, ADR 0006.
- [ ] AG026 Avaliação técnica da pesquisa com `specs/001-base-fiscal-versionada/evaluation/busca-guia-1.35.json` (página esperada citada em ≥ 90% dos casos com evidência); script reproduzível; não substitui AG014. Arquivos: `scripts/local/avaliar-pesquisa.ps1`, `evaluation/pesquisa-tecnica.md`. Depende: AG022, AG025. Rastreio: SC-PQ-001.

## Ordem sugerida

AG016 → AG017 → AG018 → AG020 → AG019 → AG021 (análise) em paralelo com AG022 (pesquisa) →
AG023 → AG024 → AG025 → AG026. AG001/AG011/AG014 condicionam o aceite produtivo, não o
desenvolvimento com dados sintéticos.

## Incremento — implementação dos dois endpoints (2026-12-02)

AG016–AG024 concluídas. Esquema `efd-006-v1` (43 registros, 309 campos) embutido; motor com ordem por
dependência, ativação e truncamento; 39 regras (ARQ, 0000, BLC, TOT, CMP, CAD, DOC, APU, CRZ);
`POST /api/v1/analises` 2.0 sem MCP com resumo `resumo-v1`; `POST /api/v1/pesquisas` 1.0 com
`resposta-v1`; ledger com `operation_type` (migração 0003) e escopo `analysis.search`; Swagger,
configuração e `deploy/` atualizados; leitura pública, `parecer-v1`, `KnowledgeQuery` e
`AnaliseSpedService` removidos. Testes de unidade e contrato: 159 aprovados (fixture
`tests/Api.Agente.Tests/Fixtures/Sped/efd-contribuicoes-sintetico-2024-01.txt` sem ocorrências e uma
variante com erro por regra). AG025 executada: Api.Agente 215/215 e Api.RAG 115/115.
Evidência: [validation/dois-endpoints.md](validation/dois-endpoints.md).

## Incremento — explicação estruturada de erros (2026-12-03)

AG027 concluída (ADR 0006). Contratos: análise 2.1, pesquisa 1.1, ProblemDetails 1.1. Api.Agente
272/272 (inclui catálogo, validador `erro-v1`, fallback, 401 sem explicação, 413/415 autenticados com
explicação `llm`, sem escopo só `system`).
