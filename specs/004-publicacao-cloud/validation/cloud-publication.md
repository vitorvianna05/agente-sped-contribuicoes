# Evidência — publicação cloud (PC007, PC009–PC011, PC013)

Data: 2026-12-08. Demo com dados públicos (Guia Prático) e arquivo SPED sintético. Nenhum token,
chave, senha ou Client Secret registrado aqui; os arquivos `deploy/*.env` preenchidos ficam fora do Git.

## Topologia publicada

| Peça | Onde | Endereço |
| --- | --- | --- |
| Api.Agente | Vercel (Container Runtime, `Dockerfile.vercel`) | `https://agente-sped-contribuicoes.vercel.app` |
| Api.RAG | Render Free (Docker, `src/Api.RAG/Dockerfile`) | `https://agente-sped-contribuicoes.onrender.com` |
| Bancos `rag` e `agente` | Neon (PostgreSQL 18.7, pgvector 0.8.6, `sa-east-1`) | papéis `rag_application` / `agente_application` |
| Identidade | Auth0 (tenant US) | APIs `https://api-rag.sped.demo` e `https://api-agente.sped.demo` |

## PC007 — Auth0

- APIs Api.RAG (`knowledge.read`, `knowledge.ingest`, `knowledge.audit`) e Api.Agente
  (`analysis.execute`, `analysis.search`, `analysis.diagnose`).
- Aplicações M2M: `agente-para-rag` (só `knowledge.read`, token em `KnowledgeMcp__BearerToken` da
  Vercel), `rag-admin` (`knowledge.ingest`/`knowledge.audit`, `sub` em
  `Authentication__CentralPermissionAssignments__0__PrincipalId` do Render) e `sofia-demo`
  (`analysis.execute`/`analysis.search`, cliente de teste).
- `/.well-known/oauth-protected-resource/mcp` da RAG anuncia o recurso público e o tenant como
  servidor de autorização.

## PC008 — Neon (revalidado)

- Migrações conferidas por checksum contra o repositório: RAG 0001–0011, agente 0001–0003.
- Papéis de aplicação sem CREATE no banco/esquema, sem posse de tabelas e sem atributos elevados
  (verificado pelo catálogo, sem DDL de teste em produção). Retenção do agente roda com o papel dono.
- Base de conhecimento: o PDF publicado era um recorte de 102 páginas (SHA-256 `aa06733d…`), com
  hit@k 1/15 na avaliação. Reingerido o Guia 1.35 completo (433 páginas, SHA-256 `60eace45…`, o mesmo
  da `LayoutPolicy`) como versão oficial `1.35-2021-06-18`; a publicação retirou a versão anterior
  (`withdrawn`). Geração ativa: 896 trechos, páginas 1–433, todos com embedding 1536.
- `scripts/local/avaliar-busca.ps1`: hit@k 1/15 → **14/15**, MRR 0,022 → **0,844** (único erro:
  `AGENTE-V1`, consulta sem acentos).

## PC009 — Render (Api.RAG)

- Variáveis a partir de `deploy/render-api-rag.env.example` (segredos: `ConnectionStrings__Rag`,
  `OpenAI__ApiKey`). Sem reingestão no Render: usa a mesma base `rag` do Neon.
- Rede do proxy: o log `Transport rejected` (commit 48f7c00) mostrou o remetente **127.0.0.1** — o
  proxy do Render entrega pelo loopback do contêiner; `10.0.0.0/8` nunca casava. Configuração final:
  `Transport__TrustedProxies__0=127.0.0.1`.

| Chamada | Resultado |
| --- | --- |
| `POST /mcp` JSON-RPC sem token | 401 `AUTHENTICATION_REQUIRED` + `WWW-Authenticate` com o recurso público |
| `POST /mcp` sem corpo | 415 (transporte aceito; MCP exige JSON) |
| HTTP sem TLS | 307 (redirecionamento do Render para HTTPS) |
| `BuscarConhecimento` com token do agente-para-rag | 200 `evidence_found`, geração `7a2d6c15…` (guia completo) |

## PC010 — Vercel (Api.Agente)

- Variáveis a partir de `deploy/vercel-api-agente.env.example` (segredos: `KnowledgeMcp__BearerToken`,
  `Llm__ApiKey`, `AgentData__ConnectionString`), `Sofia__Enabled=false`.
- Domínio de produção `agente-sped-contribuicoes.vercel.app` em `Authentication__AllowedHosts__0`.
  As URLs por deploy (`…-<hash>-<time>.vercel.app`) ficam fora de propósito: respondem 403
  `TRANSPORT_DENIED` (é o que aparece na miniatura do deploy) ou o login da Deployment Protection.
- Transporte provisório: `TrustedProxies 127.0.0.1` + `TrustedNetworks 10.0.0.0/8`; o remetente real
  ainda não foi isolado (a Api.Agente registra `Transport rejected` desde o commit a1bc9db).

| Chamada | Resultado |
| --- | --- |
| `GET /health/live` | 200 |
| `POST /api/v1/analises` e `/api/v1/pesquisas` sem token | 401 |
| `GET /` | 404 `REQUEST_REJECTED` (API sem página inicial; Swagger só em Development) |

## PC011 — Ponta a ponta público

Token do `sofia-demo` (audience Api.Agente), a partir da máquina do usuário. Registro confirmado em
`agente.executions` / `agente.consumption_attempts` no Neon:

| Operação (17:44 BRT) | Estado | Duração | Observação |
| --- | --- | --- | --- |
| Análise do `efd-contribuicoes-sintetico-2024-01.txt` | `completed` | 3,5 s | erro 0, alerta 0, informativo 0; resumo LLM gerado |
| Pesquisa "Como informar DT_INI e DT_FIN no registro 0000?" | `answered` | 35 s | cita p.68 (registro 0000); inclui o Render acordando |

Na RAG, a auditoria registrou as buscas da Vercel autenticadas pelo M2M com `evidence_found`.

## PC013 — CI no GitHub

Verde (`build-test` e `images`) do commit 2b25b71 em diante (2b25b71, 60cdead, 00a857a, 48f7c00,
0532110, a1bc9db). As execuções anteriores falhavam só na etapa Format
(`SofiaAdaptacaoTests.cs`), corrigida em 2b25b71.

## Pendências

- PC012: rollback em Vercel/Render e rotação do token M2M ainda não exercitados.
- Trocar as senhas de `neondb_owner` e `agente_application` (expostas na saída de um comando durante
  a sessão de 2026-12-08) e atualizar Vercel e user-secrets.
- `KnowledgeMcp__BearerToken` expira: gerar outro e redeployar a Vercel antes do vencimento.
- Opcional: reduzir o transporte da Vercel à entrada que casar com o remetente real.
