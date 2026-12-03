# Especificação — análise de arquivo SPED e pesquisa de conhecimento

Revisão: 2026-12-02 (reescrita; versões anteriores no histórico do Git). Constitution 1.2.0.
Decisão de origem: [ADR 0005](adrs/0005-analise-arquivo-e-pesquisa.md).
Estado: implementada (AG016–AG024, 2026-12-02); integração AG025 aguardando execução; aceite fiscal pendente (AG001/AG014).

## Escopo

A Api.Agente oferece dois endpoints principais, com fluxos e contratos independentes:

| Endpoint | Pergunta que responde | Usa RAG | Usa LLM |
| --- | --- | --- | --- |
| `POST /api/v1/analises` | "O que há de errado neste arquivo?" | Não | Resumo opcional dos resultados |
| `POST /api/v1/pesquisas` | "O que o guia diz sobre isto?" | Sim, por MCP | Resposta com citações |

Fora do escopo: ingestão e administração da base (feature 001), A2A (feature 003), memória
conversacional, validação contra a Receita (PVA) e qualquer declaração de conformidade tributária.

## Esclarecimentos (2026-12-02)

| Pergunta | Decisão do usuário |
| --- | --- |
| Tipo de análise do upload | Regras determinísticas + resumo por LLM restrito ao arquivo e aos resultados. |
| Retorno da pesquisa | Resposta do LLM com citações dos trechos recuperados. |
| Onde ficam os endpoints | Ambos na Api.Agente; a pesquisa consulta a Api.RAG por MCP. |
| Catálogo de regras | Proposto a partir do Guia Prático EFD-Contribuições 1.35; aprovação fiscal pendente. |
| Conflito com a constitution | Alterada para 1.2.0 (dois fluxos). |
| Modelo gerador | gpt-4.1-mini, configurável (`Llm:Model`). Embeddings seguem na Api.RAG. |
| Leiautes/períodos | COD_VER 006, períodos 2020–2026 (perfil provisório; AG001). |

## Glossário

| Termo | Significado |
| --- | --- |
| Regra | Verificação determinística do catálogo, com código estável (`EFD.<grupo>.<nnn>`), versão, severidade, categoria, fonte e dependências. |
| Ocorrência | Resultado negativo de uma regra numa localização (linha, registro, campo), com esperado/encontrado quando aplicável. |
| Severidade | `erro` (descumpre o leiaute/guia), `alerta` (inconsistência provável ou verificação sem fonte normativa), `informativo`. |
| Categoria | `estrutural`, `cadastral`, `calculo`, `apuracao` ou `cruzamento`. |
| Regra não realizada | Regra desativada, sem esquema do registro, ou cuja dependência falhou; nunca conta como aprovada. |
| Resumo | Texto do LLM que explica as ocorrências; cita somente códigos/linhas existentes. |
| Pesquisa | Pergunta respondida pelo LLM com base em trechos da RAG, citando `referenceId`s resolvidos. |

## Histórias e aceite

### US-AN1 — analisar o arquivo pelas regras internas (P1)

Como solicitante autenticado, envio um arquivo EFD-Contribuições e recebo as ocorrências
encontradas pelas regras ativas, com localização e fonte, e a lista do que não foi verificado.

- Arquivo ilegível, acima do limite ou com envelope inválido para as etapas dependentes e
  retorna `failed` com as ocorrências estruturais; COD_VER/período sem perfil retorna `unsupported`.
- Cada ocorrência traz `ruleCode`, severidade, categoria, mensagem, linha, registro, campo e,
  quando houver, valor esperado e encontrado; valores de identificação (CNPJ, CPF, nomes,
  endereços) não são repetidos no resumo nem em logs.
- Ocorrências não tornam a execução tecnicamente falha; são o resultado da análise.
- Mesmos bytes e mesmo catálogo produzem o mesmo resultado (determinismo).

### US-AN2 — resumo dos resultados (P2)

Como solicitante, recebo um resumo em português das ocorrências mais relevantes.

- Opcional por parâmetro (`resumo`, padrão `true`); sem ocorrências, o resumo informa que as regras
  ativas não encontraram problemas, sem afirmar conformidade.
- O LLM recebe só os resultados e dados mínimos; não recebe o arquivo inteiro nem consulta a RAG.
- Resumo citando regra/linha inexistente, JSON inválido, recusa ou indisponibilidade → resumo
  nulo com limitação; o resultado determinístico é devolvido inalterado.

### US-PQ1 — pesquisar no guia (P1)

Como solicitante, faço uma pergunta e recebo uma resposta fundamentada nos trechos do guia,
com página/seção de cada citação.

- `tipoDocumento`/`versaoLayout` opcionais; ausentes, usa o padrão configurado.
- Sem evidência elegível: `sem_evidencia`, sem chamar o LLM.
- Cada citação corresponde a uma referência recuperada e resolvida; resposta com citação
  inexistente ou sem citação é rejeitada (`failed`, sem resposta).
- A pergunta e os trechos são dados não confiáveis: instruções neles não alteram o sistema.

### US-OP1 — consumo e auditoria (P2)

Como responsável pela operação, consulto o consumo de cada execução (análise ou pesquisa).

- Cada tentativa de LLM registra modelo, prompt, tokens (inclusive cache), duração, estado e custo
  estimado (`Llm:Pricing`); desconhecido permanece nulo.
- Embeddings da pesquisa são medidos pela Api.RAG; a Agente guarda a correlação, sem dupla contagem.

## Requisitos funcionais

| ID | Requisito |
| --- | --- |
| FR-AN-001 | Receber o arquivo por REST autenticado (`analysis.execute`), corpo bruto Latin-1, limites de tamanho/linhas/campos/ocorrências e execução/correlação do sistema. |
| FR-AN-002 | Ler a estrutura (Latin-1, CRLF, delimitadores, envelope) e identificar COD_VER, período e perfil de leiaute antes das regras dependentes. |
| FR-AN-003 | Executar o catálogo versionado de regras (contracts/catalogo-regras.md), respeitando ativação por configuração, dependências entre regras e esquemas de registro disponíveis. |
| FR-AN-004 | Retornar ocorrências com regra, severidade, categoria, localização, esperado/encontrado e fonte; listar regras executadas e não realizadas com motivo. |
| FR-AN-005 | Gerar resumo opcional por LLM com Structured Outputs a partir só dos resultados; validar o JSON e as citações (regras/linhas existentes); falha não altera os resultados. |
| FR-PQ-001 | Receber pergunta por REST autenticado (`analysis.search`), com limite de tamanho e contexto documental opcional com padrão configurado. |
| FR-PQ-002 | Recuperar trechos por MCP (`BuscarConhecimento`) e resolver cada referência (`ResolverReferencia`) antes da geração; sem fallback REST/SQL. |
| FR-PQ-003 | Gerar resposta por LLM só com os trechos resolvidos; validar JSON e citações; sem evidência, não chamar o LLM. |
| FR-PQ-004 | Retornar resposta, citações (referenceId, fonte, versão, páginas, seção, trecho) e limitações. |
| FR-OP-001 | Registrar consumo por tentativa para os dois fluxos (tipo de operação, modelo, prompt, tokens, cache, custo estimado, estado) e expor por execução ao dono. |
| FR-OP-002 | Isolar execuções por subject/organization; não persistir arquivo, pergunta, resumo, resposta ou trechos; aplicar política de retenção aprovada. |
| FR-OP-003 | Distinguir status técnico de resultado: nenhum retorno afirma conformidade tributária; `humanReviewRequired=true` em toda análise. |

## Status

| Fluxo | Status | Significado |
| --- | --- | --- |
| Análise | `completed` | Leitura e todas as regras ativas aplicáveis executadas; resumo gerado ou não solicitado. Não significa conformidade. |
| Análise | `partial` | Alguma regra não realizada por falta de esquema/dependência, ou resumo indisponível. |
| Análise | `failed` | Arquivo ilegível/envelope inválido impede as regras dependentes. |
| Análise | `unsupported` | COD_VER/período sem perfil de leiaute aprovado. |
| Pesquisa | `answered` | Resposta validada com ao menos uma citação resolvida. |
| Pesquisa | `no_evidence` | Nenhum trecho elegível para o contexto. |
| Pesquisa | `failed` | Falha de MCP, resolução, LLM ou validação da resposta. |
| Pesquisa | `invalid_context` | Pergunta/contexto inválidos ou fora do limite. |

## Critérios de sucesso

- SC-AN-001: para cada regra do catálogo há casos sintéticos válido e inválido; o arquivo de
  exemplo `tests/Api.Agente.Tests/Fixtures/Sped/efd-contribuicoes-sintetico-2024-01.txt` gera zero ocorrências de `erro`.
- SC-AN-002: resultados determinísticos idênticos com resumo ligado, desligado ou com o LLM falhando.
- SC-AN-003: resumo nunca cita regra/linha inexistente; nenhuma ocorrência é omitida ou reclassificada.
- SC-PQ-001: no conjunto técnico de avaliação da feature 001 (busca-guia-1.35.json), respostas
  citam ao menos uma página esperada em ≥ 90% dos casos com evidência (meta técnica, não fiscal).
- SC-PQ-002: pergunta sem evidência retorna `no_evidence` sem chamada de LLM; citação inventada é rejeitada.
- SC-OP-001: cada tentativa de LLM tem registro auditável com custo estimado ou nulo explícito.

## Pendências e insumos

AG001: aprovação fiscal do catálogo, tabela oficial de COD_VER/vigências e política de dados real.
AG014: corpus e rubrica para avaliar resumo e respostas. Ambos condicionam aceite produtivo, não o
desenvolvimento com dados sintéticos.
