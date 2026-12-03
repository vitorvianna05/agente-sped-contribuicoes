# ADR 0005 — Dois endpoints: análise de arquivo e pesquisa de conhecimento

Data: 2026-12-02. Status: aceito. Responsável: Vitor Vianna. Substitui na ADR 0003 o fluxo único
"validação → MCP → parecer" e o uso da RAG dentro da análise do arquivo. Mantém dela o ledger de
consumo/auditoria, a validação do JSON do LLM e a política de retentativas. A pasta da feature
continua `002-validacao-sped-parecer` para preservar links; o título passa a "Análise de arquivo
SPED e pesquisa de conhecimento".

## Contexto

O fluxo implementado em `POST /api/v1/analises` validava o arquivo, buscava trechos do guia na RAG
e pedia ao LLM um parecer com citações. Na prática:

- o "parecer" misturava duas perguntas diferentes: *o que está errado neste arquivo* e
  *o que o guia diz sobre isso*;
- as validações eram só estruturais (envelope, 0000, contagem), e a consulta à RAG era montada a
  partir de códigos de regra (`KnowledgeQuery`), não de uma dúvida do usuário;
- não havia como o usuário perguntar algo sobre o guia sem enviar um arquivo.

Decisão do usuário (2026-12-02): o projeto terá dois endpoints principais.

## Decisão

1. **Análise de arquivo** — `POST /api/v1/analises` (contrato 2.0).
   - Análise exclusivamente do arquivo: leitura estrutural + **catálogo de regras internas**
     versionado (estrutura, blocos, totalizadores, campos, referências cadastrais, cálculos e
     apuração), cada regra com código, severidade, categoria e fonte no Guia Prático 1.35.
   - **Resumo opcional por LLM** (`resumo=true` por padrão), gerado só a partir dos resultados e de
     dados mínimos do arquivo; sem RAG. Cita apenas códigos de regra, registros e linhas
     existentes. Falha do resumo não altera os resultados determinísticos.
2. **Pesquisa de conhecimento** — `POST /api/v1/pesquisas` (contrato 1.0).
   - Pergunta em linguagem natural → `BuscarConhecimento` por MCP (tipo/versão informados ou
     padrão configurado) → `ResolverReferencia` → gpt-4.1-mini responde só com os trechos, citando
     `referenceId`s resolvidos. Sem evidência, devolve `sem_evidencia` sem chamar o LLM.
3. Ambos na Api.Agente. A Api.RAG segue interna (ingestão REST administrativa + MCP), sem mudança
   de contrato.
4. `POST /api/v1/sped/leitura` deixa de ser endpoint público: a leitura passa a ser a primeira etapa
   da análise. Diagnóstico (`/admin/v1/knowledge/readiness`) e health permanecem.
5. Consumo por execução para os dois fluxos: `GET /api/v1/analises/{id}/consumo` e
   `GET /api/v1/pesquisas/{id}/consumo`, mesmo ledger, com o tipo da operação registrado.

## Alterações na constitution (1.1.0 → 1.2.0)

| Regra | 1.1.0 | 1.2.0 |
| --- | --- | --- |
| §1 Propósito | Solução DEVE combinar validação, RAG e LLM. | Duas capacidades: análise de arquivo e pesquisa de conhecimento. |
| §3 Ordem lógica | Toda análise: validar → MCP → LLM → validar saída. | Análise de arquivo: validar → regras → resumo opcional (sem RAG) → validar resumo. Pesquisa: pergunta → MCP → insuficiência sem LLM → resposta → validar citações. |
| §3 Responsabilidades | Api.Agente com cliente MCP na análise. | Cliente MCP só na pesquisa; catálogo de regras na Api.Agente. |
| §4 Contratos | Um contrato de análise com evidências. | Contrato de análise (ocorrências, regras, resumo) e contrato de pesquisa (resposta, citações). |
| Princípio 1 | Regras de fontes oficiais. | + catálogo interno com código/versão/severidade/categoria/fonte; sem fonte = alerta interno. |
| Princípio 2 | LLM não substitui validadores. | + regra desativada/sem esquema/dependente que falhou = não realizada. |
| Princípio 6 | LLM não fabrica referências. | + citações restritas por fluxo (regras/linhas vs. referências RAG). |

Classificação MINOR: nenhuma obrigação removida sem substituta; a RAG continua obrigatória onde há
resposta fundamentada em manual (pesquisa) e a validação determinística continua prevalecendo.

## Alternativas consideradas

- **Manter o parecer com RAG na análise** — rejeitada pelo usuário: mistura responsabilidades e
  encarece cada análise com busca e geração.
- **Só regras, sem LLM no upload** — oferecida; o usuário preferiu o resumo, mantendo-o opcional.
- **Pesquisa direto na Api.RAG** — rejeitada: exporia a RAG publicamente e duplicaria
  autenticação/consumo de LLM fora da Api.Agente; a RAG não tem gerador (feature 001).
- **Pesquisa só com trechos (sem LLM)** — rejeitada pelo usuário; os trechos continuam no retorno
  como citações.

## Consequências

- Código a refatorar (tasks AG016+): `AnaliseSpedService` deixa de chamar MCP; `KnowledgeQuery`,
  `parecer-v1`/`parecer.schema.json` e `ParecerValidator` são substituídos por `resumo-v1` e
  `resposta-v1` com validadores próprios; `SpedReadingController` é removido;
  `SpedValidator` vira executor do catálogo; novos `PesquisaService`/`PesquisasController`.
- O contrato `analysis-rest.md` 1.0 é substituído por `analise-arquivo.md` 2.0 (mudança
  incompatível: campos `evidences`, `parecer` e `knowledgeCalls` saem da análise). Não há
  consumidor externo em produção; a transição é direta, registrada aqui.
- Testes de jornada atuais (AG013, CrossApiJourneyTests) passam a cobrir a pesquisa; a análise de
  arquivo não depende da RAG.
- O catálogo inicial é **proposto** a partir do Guia 1.35 e marcado como não aprovado fiscalmente
  (AG001); resultados nunca afirmam conformidade.
- Custos: análise com resumo ≈ 1 chamada de LLM; sem resumo, zero. Pesquisa ≈ 1 embedding (RAG) +
  1 chamada de LLM quando há evidência.
