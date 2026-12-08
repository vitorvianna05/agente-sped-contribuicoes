# Tasks — publicação cloud de demonstração

Data: 2026-11-12. Prefixo PC. Tarefas manuais (contas, painéis, segredos) são executadas pelo
usuário; nenhuma conta, recurso remoto ou deploy foi criado por esta entrega.

## Automatizáveis (concluídas)

- [X] PC001 Matriz de compatibilidade e decisões (plan.md, spec.md).
- [X] PC002 Api.RAG aceita TLS terminado em proxy confiável (`Transport:TrustedProxies/TrustedNetworks`), HTTP direto negado. Arquivos: `src/Api.RAG/Infrastructure/Configuration/RagOptions.cs`, `RagOptionsValidator.cs`, `src/Api.RAG/Program.cs`, `src/Api.RAG/Endpoints/KnowledgeEndpointRegistration.cs`, `tests/Api.RAG.Tests/Contracts/ForwardedTransportTests.cs`. Rastreio: FR-PC-003.
- [X] PC003 `Dockerfile.vercel`, `src/Api.RAG/Dockerfile` e `.dockerignore`. Rastreio: FR-PC-001.
- [X] PC004 Variáveis de ambiente de exemplo sem segredos (`deploy/`). Rastreio: FR-PC-002.
- [X] PC005 Workflow de CI (`.github/workflows/ci.yml`), passos executados localmente. Rastreio: FR-PC-005.
- [X] PC006 Build e fumaça local das imagens em Production (validation/local-smoke.md). Rastreio: SC-PC-001.

## Manuais (roteiro em quickstart.md)

- [X] PC007 Auth0: tenant, APIs "Api.RAG"/"Api.Agente" com permissões, aplicações M2M e expiração de token. Feito em 2026-12-08: tenant US, aplicações `agente-para-rag`, `rag-admin` e `sofia-demo`. Evidência: validation/cloud-publication.md (2026-12-08). Rastreio: FR-PC-003.
- [X] PC008 Neon: projeto, bancos `rag` e `agente`, papéis de aplicação, migrações com papel dono (`--migrate`, `--migrate-agent`). Feito em 2026-11-12 no projeto do usuário via CLI (`rag_application`/`agente_application` com read_write; senha do `rag_application` trocada após exposição). As connection strings de produção são geradas no cadastro do Render/Vercel. Rastreio: FR-PC-004.
- [X] PC009 Render: Web Service Docker da Api.RAG, variáveis, descoberta da rede do proxy, ingestão do Guia 1.35. Proxy do Render chega por `127.0.0.1` (`Transport__TrustedProxies__0`); guia completo reingerido no Neon (hit@k 14/15). Evidência: validation/cloud-publication.md (2026-12-08). Rastreio: FR-PC-002/003/006.
- [X] PC010 Vercel: projeto com `Dockerfile.vercel`, variáveis, descoberta da rede do proxy, health público. Domínio `agente-sped-contribuicoes.vercel.app`; transporte ainda provisório (127.0.0.1 + 10.0.0.0/8). Evidência: validation/cloud-publication.md (2026-12-08). Rastreio: FR-PC-002/003/006.
- [X] PC011 Ponta a ponta público: análise do arquivo de exemplo (sem RAG) e pesquisa no guia com citações, consumo, logs sem segredos. Análise `completed` sem erros; pesquisa `answered` citando p.68; consumo gravado no Neon. Evidência: validation/cloud-publication.md (2026-12-08). Rastreio: SC-PC-003.
- [ ] PC012 Rollback e rotação: voltar deploy anterior em Vercel/Render; trocar o token M2M; registrar evidências. Rastreio: SC-PC-004.
- [X] PC013 Primeira execução do CI no GitHub após o push. Verde a partir de 2b25b71 (antes falhava só na etapa Format). Evidência: validation/cloud-publication.md (2026-12-08). Rastreio: SC-PC-002.
