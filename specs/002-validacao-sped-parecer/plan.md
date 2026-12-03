# Plano — análise de arquivo SPED e pesquisa de conhecimento

Revisão: 2026-12-02 (reescrita). Referências: spec.md, [ADR 0005](adrs/0005-analise-arquivo-e-pesquisa.md),
constitution 1.2.0, feature 001 (RAG/MCP), feature 003 (SOFIA/A2A).

## Conformidade constitucional

| Regra | Como o plano atende |
| --- | --- |
| §3 análise de arquivo | Leitura → identificação → catálogo → resumo opcional → validação do resumo → retorno. Sem MCP. |
| §3 pesquisa | Pergunta → MCP busca/resolução → sem evidência sem LLM → resposta → validação de citações. |
| P1/P2 | Catálogo versionado com fonte por regra; regra sem esquema/desativada/dependente vira "não realizada". |
| P4 | MCP é o único acesso à RAG (somente na pesquisa); nenhum acesso ao banco da RAG. |
| P6 | Dois contratos JSON versionados (`resumo-v1`, `resposta-v1`), Structured Outputs, retentativas finitas, validação semântica. |
| P8 | Arquivo, pergunta e trechos são dados não confiáveis; prompt separa instruções de dados. |
| P10 | Ledger único por tentativa, tipo de operação `analise`/`pesquisa`, custo estimado separado do informado. |

## Contextos e organização

Um projeto (`src/Api.Agente`), camadas lógicas. Contextos delimitados:

| Contexto | Responsabilidade | Pastas |
| --- | --- | --- |
| Leitura SPED | Bytes → registros/campos preservados, envelope e limites (existente). | `Domain/Sped*`, `Validacao/SpedParser.cs` |
| Validação | Catálogo, esquemas de registro, execução de regras, ocorrências. | `Domain/Validacao/`, `Validacao/Regras/`, `Validacao/Leiaute/` |
| Análise | Caso de uso do upload; resumo opcional. | `Analise/AnaliseArquivoService.cs`, `Llm/Resumo*` |
| Pesquisa | Caso de uso da pergunta; cliente MCP; resposta. | `Pesquisa/PesquisaService.cs`, `Mcp/` (existente), `Llm/Resposta*` |
| Operação | Execuções, consumo, retenção (existente). | `Infrastructure/Persistence`, `Infrastructure/Consumption` |

Direção: Controllers → casos de uso (Analise, Pesquisa) → domínio; infraestrutura implementa portas
(`IRegraValidacao`, `IGeradorLlm`, `IConhecimentoClient`, `IAnalysisLedger`).
O domínio não conhece HTTP, MCP, OpenAI nem SQL.

## Análise de arquivo (`POST /api/v1/analises`, contrato 2.1)

1. Controller valida mídia/charset/tamanho (existente) e cria execução/correlação.
2. `ISpedParser` lê o arquivo (existente: Latin-1, CRLF, delimitadores, envelope, limites).
3. `LayoutPolicy.Profiles` identifica perfil por COD_VER e período (existente). Sem perfil → `unsupported`.
4. `MotorDeRegras` executa o catálogo em ordem de dependência sobre o documento lido:
   - Cada regra implementa `IRegraValidacao { Codigo, Versao, Severidade, Categoria, Fonte,
     Dependencias, Executar(DocumentoSped, EsquemaLeiaute) }` e devolve ocorrências.
   - Esquemas de registro (campos, tipos, tamanhos, obrigatoriedade, domínio, pai/filho) ficam
     em `Validacao/Leiaute/efd-contribuicoes-006.json`, versionado e com fonte; registro sem
     esquema gera `RECORD_SCHEMA_UNAVAILABLE` em `rulesNotPerformed` para as regras que dependem dele.
   - Ativação por configuração `Validacao:Regras:<codigo>:Ativa` (padrão: ativa) e limite
     `Validacao:MaxOcorrencias` com indicador de truncamento.
   - Valores monetários com `decimal` e tolerância explícita por regra (padrão 0,01).
5. Se `resumo=true` e houver execução válida: `IGeradorLlm` (prompt `resumo-v1`, via `MeasuredLlm`) recebe somente ocorrências (código,
   severidade, categoria, mensagem, registro, linha, campo, esperado/encontrado — campos de
   identificação mascarados), contagens e perfil. Prompt `resumo-v1`, schema `resumo.schema.json`.
   `ResumoValidator` exige JSON estrito e que cada `ruleCode`/linha citado exista nas ocorrências.
6. Status: `completed`/`partial`/`failed`/`unsupported` (spec.md). Resposta no-store.

Mapeamento do código atual: `SpedValidator` vira o adaptador do perfil + motor; regras atuais
(`EFD.LEXICAL_AND_ENVELOPE`, `EFD.0000.PERIOD`, `EFD.0000.REQUIRED`, `EFD.LAYOUT_CONTEXT`) são
substituídas pelos códigos do catálogo (tabela de transição em contracts/catalogo-regras.md).
`AnaliseSpedService` é substituído por `AnaliseArquivoService` (sem MCP). `KnowledgeQuery`,
`parecer-v1.txt`, `parecer.schema.json` e `ParecerValidator` saem. `SpedReadingController` sai.

## Pesquisa de conhecimento (`POST /api/v1/pesquisas`, contrato 1.1)

1. Controller valida JSON (`pergunta`, `tipoDocumento?`, `versaoLayout?`), tamanho
   (`Pesquisa:MaxPerguntaCaracteres`) e permissão `analysis.search`.
2. Contexto ausente → `Pesquisa:TipoDocumentoPadrao`/`VersaoLayoutPadrao` (local: EFD-Contribuicoes/1.35).
3. `IConhecimentoClient.SearchAsync(pergunta, tipo, versão)` (existente). `insufficient_evidence` →
   `no_evidence`; `technical_failure`/`invalid_context` → `failed`/`invalid_context`.
4. Cada evidência é resolvida por `ResolveAsync` e comparada (existente no fluxo atual, reaproveitado).
5. `IGeradorLlm` (prompt `resposta-v1`, via `MeasuredLlm`) recebe pergunta + trechos resolvidos (delimitados como dados), prompt
   `resposta-v1`, schema `resposta.schema.json` (`resposta`, `citacoes[referenceId]`,
   `evidenciaInsuficiente`, `limitacoes`). `RespostaValidator` exige ≥1 citação existente quando
   `evidenciaInsuficiente=false`; se o modelo declarar insuficiência, retorna `no_evidence` com os trechos.
6. Retorno com citações enriquecidas pelo sistema (fonte, versão, páginas, seção, trecho), não pelo LLM.

## LLM, dados e custos

- OpenAI SDK 2.14.0 (existente), `Llm:Model` gpt-4.1-mini, Structured Outputs estrito, sem retries
  ocultos; `MeasuredParecerLlm` generalizado para `MeasuredLlm` com `PromptVersion` por fluxo.
- `Llm:Pricing` (ADR 0004) para custo estimado; tokens em cache registrados.
- Ledger: coluna `operation_type` (`analise`/`pesquisa`) em `agente.executions` (migração 0003);
  `knowledge_calls` só em pesquisas. Nada de arquivo, pergunta, resumo ou resposta persistido.
- Envio ao provedor: análise envia só resultados com identificação mascarada; pesquisa envia a
  pergunta e os trechos públicos do guia.
- Explicação de erros (ADR 0006): prompt `erro-v1` com código, catálogo e findings mascarados;
  catálogo determinístico `CatalogoErros` como fallback e para códigos da IA/auditoria/infra e
  `NO_EVIDENCE`; `ExplicacaoErro:UsarIa`/`MaxOcorrencias`. Exceções de chamadores autenticados
  abrem a execução (`EnsureStartedAsync`) para medir o consumo.

## Segurança

JWT (`Authentication:*`), escopos `analysis.execute` (análise e consumo de análise),
`analysis.search` (pesquisa e consumo de pesquisa), `analysis.diagnose` (diagnóstico). Borda HTTP
da ADR 0002 da feature 003 (CORS opcional, TLS via proxy confiável). Modo Development loopback sem
JWT mantido.

## Testes

- Unit: cada regra com casos válido/inválido; motor (dependências, ativação, truncamento);
  validadores de resumo/resposta; mascaramento.
- Contract: envelopes 2.0/1.0, schemas `resumo-v1`/`resposta-v1`, Swagger.
- Integration: análise sem RAG (servidor MCP ausente não afeta); pesquisa contra a Api.RAG real
  (`RealRagServer`, reaproveitando AG013) com sem evidência, falha MCP, citação inventada, token recusado.
- Evaluation (AG014): corpus/rubrica para resumo e respostas; SC-PQ-001 com o conjunto técnico.

## Transição

Contrato da análise muda de 1.0 para 2.0 (incompatível: saem `evidences`, `parecer`,
`knowledgeCalls`; entram `findings`, `rules`, `summary`). Sem consumidor externo em produção:
substituição direta, Swagger e quickstart atualizados juntos. `/api/v1/sped/leitura` removido.
