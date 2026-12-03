# Executar a Api.Agente — análise de arquivo e pesquisa

Revisão: 2026-12-03 (ADR 0005/0006, AG024/AG027). Contratos: [análise 2.1](contracts/analise-arquivo.md),
[pesquisa 1.1](contracts/pesquisa.md), [catálogo de regras](contracts/catalogo-regras.md).
Nenhum resultado equivale a conformidade fiscal; o catálogo está proposto, sem aprovação (AG001).

## Testes

```powershell
dotnet restore AgenteSpedContrib.slnx --locked-mode
dotnet build AgenteSpedContrib.slnx --no-restore
dotnet test --project tests/Api.Agente.Tests/Api.Agente.Tests.csproj --no-build -- --filter-trait "Category=Unit"
dotnet test --project tests/Api.Agente.Tests/Api.Agente.Tests.csproj --no-build      # todos; integração exige Docker
dotnet format AgenteSpedContrib.slnx --verify-no-changes --no-restore
```

Unidade/contrato não usam rede, banco ou OpenAI. Integração usa PostgreSQL descartável
(Testcontainers), servidor MCP sintético em outro processo e a Api.RAG real (`--rag-server`).
O arquivo de exemplo íntegro fica em `tests/Api.Agente.Tests/Fixtures/Sped/` (Latin-1, CRLF; bytes
preservados pelo `.gitattributes`).

## Configuração local

Base: `appsettings.Development.Example.json` (copiado por `scripts/local/setup-agente.ps1`) e User
Secrets para conexões/chaves. Seções relevantes:

| Seção | Uso |
| --- | --- |
| `AgentData` | Conexão e política do ledger (obrigatório nos dois endpoints; sem ela → 503 `AUDIT_NOT_CONFIGURED`). |
| `LayoutPolicy:Profiles` | COD_VER + vigência → perfil; sem perfil a análise é `unsupported`. |
| `Validacao` | `MaxOcorrencias`, `MaxOcorrenciasResumo`, `Regras:<codigo>:Ativa`. |
| `Pesquisa` | `MaxPerguntaCaracteres`, `TipoDocumentoPadrao`, `VersaoLayoutPadrao` (local: EFD-Contribuicoes/1.35). |
| `Llm` | Modelo, chave, limites e `Pricing` (resumo e resposta). |
| `KnowledgeMcp` | Endpoint MCP da Api.RAG (só a pesquisa usa). |

Após atualizar o código: `dotnet run --project src/Api.Agente --launch-profile Api.Agente -- --migrate-agent`
(migração 0003: tipo de operação no ledger).

## Análise de arquivo

```powershell
Invoke-RestMethod -Method Post -Uri 'https://localhost:60996/api/v1/analises?resumo=true' -SkipCertificateCheck `
  -ContentType 'text/plain; charset=iso-8859-1' -InFile tests/Api.Agente.Tests/Fixtures/Sped/efd-contribuicoes-sintetico-2024-01.txt
```

Retorna `status` (completed/partial/failed/unsupported), `findings` (regra, severidade, categoria,
linha, registro, campo, esperado/encontrado, fonte), `rules` (executadas e não realizadas com motivo),
`summary` (ou nulo) e `limitations`. `resumo=false` não chama o LLM. Sem a Api.RAG funciona igual.
Em failed/unsupported vem `errorExplanation` (`summary`, `probableCause`, `impact`, `steps`, `origin`):
gerada pelo prompt `erro-v1` (`origin=llm`) ou pelo catálogo (`origin=system`, com `resumo=false`,
`ExplicacaoErro:UsarIa=false` ou falha da IA). Erros HTTP de chamador autenticado (413, 415, 503…) trazem
o mesmo objeto no ProblemDetails; 401/403 não.

## Pesquisa

```powershell
Invoke-RestMethod -Method Post -Uri 'https://localhost:60996/api/v1/pesquisas' -SkipCertificateCheck `
  -ContentType 'application/json' -Body '{"pergunta":"Como informar DT_INI e DT_FIN no registro 0000?"}'
```

Exige a Api.RAG com o guia ingerido. Retorna `answered` com `citations` (página, seção, trecho),
`no_evidence` (sem chamar o LLM quando a busca não acha nada), `invalid_context` ou `failed` com código;
fora de `answered` há `errorExplanation` (no_evidence sempre do catálogo).

## Consumo

`GET /api/v1/analises/{id}/consumo` e `GET /api/v1/pesquisas/{id}/consumo`: só o dono e o mesmo tipo
de execução; tentativas do LLM com tokens, cache e custo estimado (`Llm:Pricing`).

## Swagger (Development)

`https://localhost:60996/swagger`. Análise: **POST /api/v1/analises** → Try it out →
application/octet-stream → selecionar o arquivo original. Pesquisa: **POST /api/v1/pesquisas** com JSON.
JWT ativo: **Authorize** com o token da Api.Agente (`analysis.execute` para análise, `analysis.search`
para pesquisa). Modo Development loopback dispensa o token.

## SOFIA/INFIS

A2A (feature 003) ainda não implementado; os endpoints REST acima não são RPC A2A.
