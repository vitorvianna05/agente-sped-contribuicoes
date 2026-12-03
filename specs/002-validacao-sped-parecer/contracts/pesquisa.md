# Pesquisa de conhecimento — contrato REST 1.1

Data: 2026-12-02. ADR 0005. 1.1 (2026-12-03, ADR 0006): `errorExplanation` fora de answered. Consome as tools MCP da feature 001 sem alterar seu contrato.

## POST /api/v1/pesquisas

- Permissão `analysis.search`. `Content-Type: application/json`.
- Corpo:

```json
{ "pergunta": "Como informar a data inicial e final da escrituração no registro 0000?",
  "tipoDocumento": "EFD-Contribuicoes", "versaoLayout": "1.35" }
```

  `tipoDocumento` e `versaoLayout` opcionais (ambos ou nenhum); ausentes, valem
  `Pesquisa:TipoDocumentoPadrao`/`Pesquisa:VersaoLayoutPadrao`. `pergunta` obrigatória,
  até `Pesquisa:MaxPerguntaCaracteres` (padrão 1000). Campos extras são rejeitados.
- Resposta HTTP 200, `no-store`, `X-Correlation-Id`:

```json
{
  "contractVersion": "1.1",
  "executionId": "uuid",
  "correlationId": "string",
  "status": "answered | no_evidence | failed | invalid_context",
  "errorCode": null,
  "context": { "tipoDocumento": "EFD-Contribuicoes", "versaoLayout": "1.35" },
  "answer": "No registro 0000, DT_INI e DT_FIN informam …",
  "citations": [
    {
      "referenceId": "uuid", "issuer": "RFB", "officialIdentifier": "guia-pratico-efd-contribuicoes",
      "officialVersion": "1.35", "physicalPages": [67], "section": "Registro 0000: Abertura do Arquivo Digital …",
      "text": "trecho exato recuperado", "score": 0.75
    }
  ],
  "limitations": ["FISCAL_SUFFICIENCY_NOT_ASSESSED"],
  "knowledgeCalls": [{ "operation": "BuscarConhecimento", "remoteCorrelationId": "…", "status": "evidence_found", "referenceIds": ["uuid"] }],
  "errorExplanation": null
}
```

| Condição | status | answer / citations |
| --- | --- | --- |
| Pergunta vazia, longa ou contexto incompleto | invalid_context | null / [] ; sem MCP. |
| RAG sem trecho elegível (ou modelo declara insuficiência) | no_evidence | null / trechos recuperados, se houver; sem LLM no primeiro caso. |
| MCP, resolução, LLM ou validação da resposta falham | failed | null / [] ; código técnico (`KNOWLEDGE_*`, `LLM_*`, `ANSWER_INVALID`). |
| Resposta validada com citações resolvidas | answered | texto / só as referências citadas. |

`citations` é montado pelo sistema a partir das evidências resolvidas; o LLM só indica
`referenceId`s. Erros HTTP como na análise (401/403/413/415/503/504), com `errorExplanation` nos
ProblemDetails para chamador autenticado.

`errorExplanation` (ADR 0006, mesmo formato da análise) é obrigatória em invalid_context,
no_evidence e failed e `null` em answered; `code` = `errorCode`, ou `NO_EVIDENCE` quando
no_evidence não tem código. Origem por caso:

| status / código | origem |
| --- | --- |
| invalid_context (`QUESTION_INVALID`, `CONTEXT_REQUIRED`, `KNOWLEDGE_CONTEXT_INVALID`) | `llm` (`erro-v1`), catálogo se a IA falhar |
| failed por `KNOWLEDGE_*` | `llm`, catálogo se a IA falhar |
| failed por `LLM_*` ou `ANSWER_INVALID` | `system` (a IA não explica a própria falha) |
| no_evidence (`NO_EVIDENCE`) | `system` — sem evidência não há LLM (constitution 1.2.0) |

## JSON da resposta (`resposta-v1`)

Schema `src/Api.Agente/Llm/resposta.schema.json`, estrito: `resposta` (string),
`citacoes[]` (referenceId), `evidenciaInsuficiente` (bool), `limitacoes[]`. Validação: citações
únicas e presentes no contexto resolvido; `evidenciaInsuficiente=false` exige ≥1 citação; sem
campos extras. Entrada do modelo: pergunta e trechos delimitados como dados não confiáveis.

## GET /api/v1/pesquisas/{executionId}/consumo

Permissão `analysis.search`; só o dono. Tentativas de LLM (prompt `resposta-v1`) e
`knowledgeCalls` com a correlação remota; embeddings ficam no consumo da Api.RAG.
