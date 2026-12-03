# Análise de arquivo — contrato REST 2.1

Data: 2026-12-02. Substitui o contrato 1.0 (`analysis-rest.md`, removido; ADR 0005).
2.1 (2026-12-03, ADR 0006): `errorExplanation` em failed/unsupported e nos ProblemDetails.

## POST /api/v1/analises

- Permissão `analysis.execute`. Corpo: bytes do arquivo SPED, `application/octet-stream` ou
  `text/plain; charset=iso-8859-1`. Sem JSON, multipart ou caminho local.
- Query: `resumo` (bool, padrão `true`).
- Limites: `Limits:MaxRequestBytes`, `SpedParser:*`, `Validacao:MaxOcorrencias`, `Limits:TimeoutSeconds`.
- Resposta HTTP 200, `Cache-Control: no-store`, `X-Correlation-Id`.

```json
{
  "contractVersion": "2.1",
  "executionId": "uuid",
  "correlationId": "string",
  "status": "completed | partial | failed | unsupported",
  "errorCode": null,
  "document": {
    "encoding": "iso-8859-1", "sha256": "hex", "bytesRead": 2993, "physicalLineCount": 89,
    "declaredLayoutCode": "006", "periodFrom": "2024-01-01", "periodThrough": "2024-01-31",
    "layoutProfile": { "documentType": "EFD-Contribuicoes", "knowledgeLayoutVersion": "1.35", "approvalReference": "..." }
  },
  "rules": {
    "catalogVersion": "efd-006-v1",
    "executed": ["EFD.ARQ.001", "..."],
    "notPerformed": [{ "ruleCode": "EFD.CMP.001", "reason": "RECORD_SCHEMA_UNAVAILABLE", "records": ["F100"] }]
  },
  "findings": [
    {
      "ruleCode": "EFD.APU.006", "ruleVersion": 1, "severity": "erro", "category": "apuracao",
      "message": "Soma dos M205 (80,00) difere do valor a recolher do M200 campo 08 (82,50).",
      "lineNumber": 33, "record": "M205", "field": "VL_DEBITO",
      "expected": "82,50", "found": "80,00",
      "source": "Guia Prático EFD-Contribuições 1.35, Registro M205"
    }
  ],
  "findingCounts": { "erro": 1, "alerta": 0, "informativo": 0 },
  "findingsTruncated": false,
  "summary": {
    "text": "…",
    "highlights": [{ "ruleCode": "EFD.APU.006", "lineNumbers": [33] }],
    "limitations": ["…"]
  },
  "limitations": ["FISCAL_SUFFICIENCY_NOT_ASSESSED", "CATALOG_NOT_FISCALLY_APPROVED"],
  "humanReviewRequired": true,
  "errorExplanation": null
}
```

| Condição | status | Observação |
| --- | --- | --- |
| Envelope/leitura impede regras dependentes | failed | findings estruturais; demais regras em notPerformed; sem resumo. |
| COD_VER/período sem perfil | unsupported | EFD.0000.001; sem regras dependentes; sem resumo. |
| Todas as regras ativas aplicáveis executadas e resumo ok ou não pedido | completed | Pode haver findings `erro`; não é conformidade. |
| Regra não realizada (esquema/dependência) ou resumo indisponível | partial | Motivo em notPerformed/limitations (`SUMMARY_UNAVAILABLE`). |

`summary` é `null` quando `resumo=false`, quando o status é failed/unsupported ou quando o resumo
falha (com `SUMMARY_UNAVAILABLE` em `limitations`). Sem findings, o resumo diz que as regras ativas
não encontraram problemas, sem afirmar conformidade.

## Explicação estruturada do erro (`errorExplanation`, ADR 0006)

Obrigatória quando `status` é failed/unsupported (com `code` igual a `errorCode`) e `null` em
completed/partial:

```json
"errorExplanation": {
  "code": "STRUCTURAL_FAILURE",
  "summary": "…",
  "probableCause": "…",
  "impact": "…",
  "steps": ["…", "…"],
  "origin": "llm | system"
}
```

- `origin=llm`: gerada pelo prompt `erro-v1` (schema `src/Api.Agente/Llm/erro.schema.json`) a partir
  do código, da explicação do catálogo e de até `ExplicacaoErro:MaxOcorrencias` findings; validada
  (textos não vazios ≤ 800 caracteres, 1–6 passos, sem campos extras) e registrada no consumo da
  execução como tentativa `erro-v1`.
- `origin=system`: catálogo determinístico (`CatalogoErros`), usado quando `resumo=false`,
  `ExplicacaoErro:UsarIa=false`, o código é da própria IA/auditoria/infra ou desconhecido, ou a IA
  falha. A falha da explicação nunca muda status, findings nem HTTP.

Erros HTTP: 401/403 autenticação/permissão; 413 limite; 415 mídia/charset; 503 auditoria ou
configuração ausente; 504 prazo. ProblemDetails (contrato 1.1) com `contractVersion`, `correlationId`, `code`, `executionId`, `lineNumber` e, para chamador
autenticado (não 401/403), `errorExplanation` no mesmo formato. Com o escopo da rota, a
explicação pode vir da IA e o consumo fica na execução `executionId` (estado `failed`); sem ele,
ou anônimo no 413 antecipado, só catálogo ou nenhuma explicação. Sem mensagens internas.

## JSON do resumo (`resumo-v1`)

Schema `src/Api.Agente/Llm/resumo.schema.json`, Structured Outputs estrito:
`text` (string), `highlights[]` (`ruleCode`, `lineNumbers[]`), `limitations[]`. Validação:
sem campos extras; cada `ruleCode` existe em `findings`; cada linha pertence a uma ocorrência
daquela regra; nenhum finding é contradito como "corrigido". Entrada do modelo: findings com
CNPJ/CPF/nomes/endereços mascarados, contagens, perfil e catálogo; nunca o arquivo inteiro.

## GET /api/v1/analises/{executionId}/consumo

Mesma permissão; somente o dono (subject + organization_id). Tentativas de LLM do resumo
(modelo, prompt `resumo-v1`, tokens, cache, custo estimado, estado); análise sem resumo tem
`attempts` vazio. 404 para execução de outro dono, expirada ou inexistente.
