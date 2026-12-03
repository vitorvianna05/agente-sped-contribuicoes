# Evidência — análise de arquivo e pesquisa (AG016–AG025)

Data: 2026-12-02. ADR 0005, constitution 1.2.0. Sem chamada OpenAI real; gerador sintético nos testes.

## Implementado

| Task | Entrega |
| --- | --- |
| AG016 | `Validacao/Leiaute/efd-contribuicoes-006.json` (43 registros, 309 campos, nível/pai, tipo, decimais, tamanho fixo, domínio, fonte) e `EsquemaLeiaute` verificado no carregamento. |
| AG017 | `Domain/Validacao` (Regra, Ocorrência, Severidade, Categoria, motivos) e `MotorDeRegras` (ordem topológica, ativação, dependência que falhou, truncamento). |
| AG018/AG019 | 39 regras em `Validacao/Regras` (ARQ, 0000, BLC, TOT, CMP, CAD, DOC, APU, CRZ), DV de CNPJ (inclusive alfanumérico), CPF e chave NF-e. |
| AG020 | `AnaliseArquivoService` + `POST /api/v1/analises` 2.0 sem MCP; status completed/partial/failed/unsupported. |
| AG021 | Resumo `resumo-v1` (Structured Outputs), `ResumoValidator` (só regras/linhas existentes), identificação mascarada; falha → `SUMMARY_UNAVAILABLE`. |
| AG022 | `PesquisaService` + `POST /api/v1/pesquisas` 1.0; busca/resolução MCP; `resposta-v1`; `RespostaValidator`. |
| AG023 | Migração `0003_operation_type`, consumo por tipo, escopo `analysis.search`. |
| AG024 | Swagger, quickstart, configuração e `deploy/` atualizados; leitura pública e fluxo de parecer removidos. |

## Resultados

- Build da solução: 0 avisos, 0 erros. `dotnet format --verify-no-changes`: sem alterações.
- Unidade: 153 aprovados — exemplo íntegro sem ocorrências e com as 39 regras executadas; uma variante
  com erro por regra (29 mutações de campo + 6 de linha), severidade/categoria/fonte conferidas;
  motor; esquema; análise (resumo ligado/desligado, falhas do LLM não alteram ocorrências, arquivos
  impeditivos sem LLM); pesquisa (sem evidência sem LLM, citação inventada rejeitada, falhas MCP).
- Contrato: 6 aprovados (envelopes 2.0/1.0 e JSON do modelo separado).
- Integração (AG025, executada em 2026-12-02 com Docker): suíte Api.Agente completa **215/215**,
  zero ignorados; Api.RAG **115/115**. Cobertura: upload HTTP (permissão, contrato 2.0, ocorrência
  localizada, charset/tamanho/vazio/linha longa/chunked/mídia); análise com PostgreSQL próprio
  (consumo do resumo, isolamento por dono e por tipo, `operation_type` persistido); análise com MCP
  indisponível sem efeito; pesquisa com servidor MCP separado (resposta citando referência resolvida,
  `knowledge_calls` persistidas, sem evidência, falha remota, referência trocada →
  `KNOWLEDGE_RESPONSE_INVALID`, citação inventada, recusa); pesquisa contra a Api.RAG real (resposta
  com citação real, sem documentos, falha de embeddings, token recusado, citação inventada, modelo que
  declara insuficiência); 503 sem política de dados; Swagger e CORS/TLS nos endpoints novos;
  migração 0003 em banco descartável.

## Execução real (2026-12-02)

Api.Agente local (código desta entrega) com ledger no Neon (migração 0003 aplicada por `--migrate-agent`),
gpt-4.1-mini real e Api.RAG local sobre o banco Docker com o Guia 1.35 já ingerido (perfil v5):

| Caso | Resultado |
| --- | --- |
| Análise do exemplo íntegro, com resumo | `completed`, 39 regras, 0 ocorrências; resumo sem afirmar conformidade; US$ 0,0004. |
| Análise com M205 alterado (80,00) | `completed`, 1 erro EFD.APU.006 em M205.VL_DEBITO (linha 32), esperado 82,50; resumo cita a regra/linha e orienta ajustar M205 ou M200. |
| Pesquisa "DT_INI e DT_FIN no registro 0000" | `answered`, citação p.68 (Registro 0000); US$ 0,0027. |
| Consumo da análise pelo caminho de pesquisas | 404 (isolamento por tipo). |

Achado corrigido durante o teste: a primeira versão da EFD.APU.006 apontava o M200 como campo
divergente e o resumo sugeria corrigir só o M200. A ocorrência passou a apontar o M205 (onde está o
débito por código de receita), com os dois valores e a linha do M200 na mensagem.

## Limites

Catálogo proposto, sem aprovação fiscal; páginas "a confirmar" no catálogo; registros fora do esquema
ficam com verificação de campos não realizada; cruzamentos só com os blocos A/D/F/I/1 sem dados;
qualidade do resumo e das respostas depende de AG014.

## Explicação estruturada de erros — AG027 (2026-12-03)

ADR 0006. Api.Agente **272/272** (Release; inclui `CatalogoErrosTests`, validador `erro-v1`,
fallback para o catálogo em saída inválida/recusa/incompleta, 401 e 413 anônimo sem explicação,
413/415 autenticados com explicação `llm`, sem escopo da rota só `system`). `dotnet format` limpo.

Execução real (OpenAI `gpt-4.1-mini`, ledger no Neon, Api.Agente temporária em Release; Api.RAG
apontada para porta fechada):

| Caso | HTTP | status / code | origin |
| --- | --- | --- | --- |
| Análise COD_VER 005 (`resumo=true`) | 200 | unsupported / LAYOUT_NOT_SUPPORTED | llm |
| Análise DT_INI inválida (`resumo=false`) | 200 | failed / STRUCTURAL_FAILURE | system |
| Upload com `charset=utf-8` | 415 | ProblemDetails 1.1 / ENCODING_NOT_SUPPORTED | llm |
| Pesquisa com pergunta vazia | 200 | invalid_context / QUESTION_INVALID | llm |
| Pesquisa com Api.RAG fora | 200 | failed / KNOWLEDGE_UNAVAILABLE | llm |
| Rota inexistente autenticada | 404 | ProblemDetails 1.1 / REQUEST_REJECTED | llm |

O consumo da execução do 415 (aberta pela exceção) mostrou 1 tentativa `erro-v1` `succeeded`,
367/217 tokens, custo estimado 0,000494 USD. Os textos da IA seguiram a referência do catálogo,
citaram linha/campos dos dados e não declararam conformidade. Observação: o modelo tende a usar os
6 passos permitidos; a avaliação de qualidade fica em AG014.
