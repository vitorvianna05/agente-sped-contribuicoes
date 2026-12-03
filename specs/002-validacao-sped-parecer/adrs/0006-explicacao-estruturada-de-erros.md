# ADR 0006 — Explicação estruturada de erros

Data: 2026-12-03. Status: aceito. Responsável: Vitor Vianna. Complementa a ADR 0005 (dois endpoints).

## Contexto

Falhas chegavam ao chamador só como `status` + `errorCode` (envelope) ou `code` (ProblemDetails).
Isso basta para máquinas, mas não diz ao usuário o que aconteceu nem o que fazer. A pedido do usuário
(2026-12-03): uma resposta estruturada da IA para os casos de erro, inclusive exceções.

Decisões do usuário:

- **Escopo:** falhas após a autenticação. Entram failed/unsupported da análise,
  failed/invalid_context/no_evidence da pesquisa e as exceções técnicas de chamadores autenticados
  (413, 415, 503, 504 etc.). 401/403 não recebem explicação nem chamam a IA.
- **Sem IA:** mesmo formato, com texto do sistema (catálogo determinístico, `origin=system`).
- **HTTP:** os códigos atuais ficam. O mesmo objeto `errorExplanation` vai no envelope de negócio e
  nos ProblemDetails.

## Decisão

1. Objeto `errorExplanation` = `code`, `summary`, `probableCause`, `impact`, `steps[1..6]`, `origin`
   (`llm` | `system`). `code` e `origin` são sempre do sistema.
2. **Catálogo determinístico** (`CatalogoErros`): uma entrada em português por código devolvido
   pela Api.Agente e uma genérica para código desconhecido. Serve de base factual para a IA e de
   resposta quando a IA não pode ou não deve ser usada.
3. **IA (`erro-v1`)**: Structured Outputs estrito (`erro.schema.json`). A entrada é operação,
   status, código, linha, a explicação do catálogo e até `ExplicacaoErro:MaxOcorrencias` findings
   (mesmos campos do resumo, sem `expected/found`). Nunca recebe o arquivo, a exceção ou a pergunta.
   A saída é validada: textos não vazios ≤ 800 caracteres, 1–6 passos, sem campos extras. Cada
   chamada passa por `MeasuredLlm`, com tentativas, custo e ledger.
4. **Quando a IA não é usada** (resposta `system`):
   - `ExplicacaoErro:UsarIa=false`;
   - análise com `resumo=false`;
   - códigos da própria IA (`LLM_*`, `ANSWER_INVALID`);
   - códigos de auditoria e infra (`AUDIT_*`, `OPERATION_TIMEOUT`, `DEPENDENCY_UNAVAILABLE`,
     `PARSER_NOT_CONFIGURED`, `IDENTITY_REQUIRED`, `EXECUTION_*`);
   - código desconhecido;
   - `NO_EVIDENCE`: a constitution 1.2.0 não admite LLM sem evidência.

   Qualquer falha da IA ou do ledger durante a explicação também devolve o catálogo. A explicação
   nunca muda `status`, `findings`, o HTTP ou o estado da execução.
5. **Exceções (ProblemDetails)**: só para chamador autenticado com `sub`. No 413 antecipado, a
   autenticação é feita sob demanda.
   - Com o escopo da rota (`analysis.execute` em `/api/v1/analises`, `analysis.search` em
     `/api/v1/pesquisas`):
     - a execução `executionId` é aberta se ainda não existir (`IAnalysisLedger.EnsureStartedAsync`,
       idempotente);
     - a tentativa `erro-v1` é registrada;
     - a execução é concluída como `failed`; se o caso de uso já a concluiu, prevalece o estado dele.
   - Sem o escopo da rota, ou em outras rotas, a explicação vem do catálogo, sem custo.
6. Versões: análise 2.1, pesquisa 1.1, ProblemDetails 1.1.

## Consequências

- Uma chamada a mais ao LLM por falha explicável. Quando há IA, a explicação é medida em
  `GET …/consumo` como prompt `erro-v1`. Custo controlável por `ExplicacaoErro:UsarIa`.
- Latência maior nas respostas de erro com IA, limitada por `Llm:TimeoutSeconds` e por
  `Limits:TimeoutSeconds`. Em 504, a explicação é sempre do catálogo.
- Os textos do catálogo citam chaves de configuração (ex.: `AgentData:ConnectionString`) para o
  operador; não contêm segredos, pilhas nem hosts.
- Riscos e limites:
  - a IA pode deixar o texto menos preciso que o catálogo; o prompt proíbe inventar causas e manda
    usar a referência como base;
  - a avaliação humana dessas explicações entra em AG014.
