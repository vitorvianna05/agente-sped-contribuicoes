# Quickstart — servidor A2A da Api.Agente para a SOFIA

Estado em 2026-12-08: AA002–AA008 implementadas com dados sintéticos. Valores reais de idAgente, URL,
credencial e limites dependem do acordo AA001; a validação com a SOFIA real é AA009. A consolidação
final deste guia é AA010. Decisões: [ADR 0003](adrs/0003-servidor-a2a-sdk.md).

## Ligar localmente

No `src/Api.Agente/appsettings.Development.json` (cópia do `.Example`), seção `Sofia`:

```json
"Sofia": { "Enabled": true, "AgentId": "agente-sped-contribuicoes", "AgentName": "Agente SPED Contribuições",
  "PublicUrl": "https://localhost:60996/a2a", "MaxDocumentos": 5, "MaxCaracteresPorDocumento": 4000000,
  "MaxCaracteresTotal": 4000000, "MaxCaracteresPergunta": 2000, "MaxTarefasEmMemoria": 100 }
```

O token precisa do escopo `sofia.a2a` (o modo local de autenticação já o inclui, só em loopback).
`Limits:MaxRequestBytes` limita o corpo JSON-RPC inteiro.

## Rotas

| Rota | Acesso | Conteúdo |
| --- | --- | --- |
| `GET /.well-known/agent-card.json` | público | Agent Card 0.3.0, skill `analisar_documentos`, Bearer `sofia.a2a` |
| `POST /a2a` | JWT + `sofia.a2a` | JSON-RPC 2.0: `message/send`, `tasks/get`, `tasks/cancel` |

Requisição: [message-send.request.json](examples/message-send.request.json) — o `text` do TextPart é a
`SolicitacaoAnaliseSofia` serializada. Resposta: Task `completed` com o Artifact `analise-sofia-v1`
([exemplo](examples/message-send.response.json)). Contrato inválido volta como erro JSON-RPC
`-32602` com o código no início da mensagem (`VERSAO_NAO_SUPORTADA: ...`); falha técnica volta como
Task `failed` com `CÓDIGO: resumo` em `status.message`.

```powershell
curl.exe -s https://localhost:60996/.well-known/agent-card.json
```

## Testes

```powershell
dotnet test tests/Api.Agente.Tests -- --filter-class "Api.Agente.Tests.Integration.SofiaA2aTests"
```

```powershell
dotnet test tests/Api.Agente.Tests -- --filter-class "Api.Agente.Tests.Integration.SofiaInteroperabilityTests"
```

```powershell
dotnet test tests/Api.Agente.Tests -- --filter-class "Api.Agente.Tests.Unit.SofiaAdaptacaoTests"
```

```powershell
dotnet test tests/Api.Agente.Tests -- --filter-class "Api.Agente.Tests.Contracts.SofiaContractTests"
```

A interoperabilidade sobe duas instâncias da Api.Agente e roda a SOFIA simulada em outro processo
(`Api.Agente.Tests.dll --sofia-client`) com o cliente oficial `A2AClient`.
