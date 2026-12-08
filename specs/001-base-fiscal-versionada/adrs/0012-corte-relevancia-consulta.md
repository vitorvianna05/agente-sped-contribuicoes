# ADR 0012 — Corte de relevância da consulta (`Retrieval:MinTopScore`)

Data: 2026-12-07. Status: aceito (perfis removidos pela ADR 0013; `Threshold`/`TopK` agora em `Retrieval`). Responsável: Vitor Vianna. Complementa a ADR 0009 (o perfil
define `Threshold`/`TopK`) e a ADR 0011 (busca híbrida: a ordem é da fusão, `score` é o cosseno).

## Contexto

A busca híbrida sempre devolve até `TopK` trechos quando há documento elegível. O índice textual
casa palavras soltas: "receita de bolo de cenoura" trouxe "Receita Bruta" do 0900. Uma pergunta
sem relação com o guia saía como `evidence_found`. Na Api.Agente isso significava uma chamada
paga ao LLM apenas para ele concluir que não havia evidência.

O `Threshold` do perfil, que corta trecho a trecho, não serve para isso. Ele faz parte da
identidade do perfil de processamento, conferida em `RequireProfileAsync`, e mudá-lo exige
reingerir o documento.

Medição no Guia 1.35 (2026-12-07), com `text-embedding-3-small` e o perfil de desenvolvimento v5.
Cada número é o maior cosseno entre os trechos devolvidos:

| Grupo | Consultas | Faixa do maior cosseno | Média |
| --- | --- | --- | --- |
| Perguntas sobre o guia | 18 | 0,40 – 0,77 | 0,67 |
| Fora do assunto, sem relação com tributos (bolo, futebol, Wi-Fi…) | 9 | 0,14 – 0,29 | — |
| Tributárias de outro tema (ICMS-SP, IRPF, NFS-e) | 3 | 0,46 – 0,58 | — |

## Decisão

1. Nova opção `Retrieval:MinTopScore`, fora do perfil. Quando configurada, se o maior cosseno
   entre os resultados ficar abaixo dela, `BuscarConhecimento` devolve `insufficient_evidence`
   sem evidências, com a limitação `BELOW_RELEVANCE_THRESHOLD`. Sem a opção, não há corte, como
   antes.
2. O valor fica entre -1 e 1 e é validado no startup.
3. Valor recomendado: **0,35** para `text-embedding-3-small`. Corta as perguntas sem relação e
   mantém todas as do guia, com margem de 0,05 sobre a menor (0,40, "diferença entre C100 e
   C170").
4. Perguntas tributárias de outro tema não são separáveis só pelo score. Continuam indo ao LLM,
   que declara a evidência insuficiente (`no_evidence` na Api.Agente).

## Consequências

- Na Api.Agente, pergunta sem relação vira `no_evidence` sem chamar o LLM, sem
  `ResolverReferencia` e com explicação do catálogo (constitution 1.2.0).
- O corte é por consulta, não por trecho: quando passa, os 5 trechos são devolvidos como antes.
- O valor depende do modelo de embedding. Ao trocar de modelo ou perfil, recalibrar com o
  procedimento da ADR 0011 (`scripts/local/avaliar-busca.ps1 -Detalhar` e perguntas fora do
  escopo).
- Contrato MCP 1.0 inalterado: só uma nova limitação dentro do status já existente.
- Ainda não houve avaliação oficial (T069/T077).
