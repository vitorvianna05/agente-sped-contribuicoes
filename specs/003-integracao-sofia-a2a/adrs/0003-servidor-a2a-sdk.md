# ADR 0003 — Servidor A2A da Api.Agente com o SDK A2A 0.3.4-preview

Data: 2026-12-08. Status: aceito. Responsável: Vitor Vianna. Skill aplicada: `sofia-a2a-implementacao`.
Escopo: Api.Agente (AA003–AA008). Complementa a ADR 0001 (SOFIA orquestradora) e a ADR 0002 (borda HTTP).

## Contexto

O perfil fixado é A2A v0.3.x com JSON-RPC 2.0. No NuGet há o SDK oficial `A2A`/`A2A.AspNetCore` em duas
linhas: 0.3.x-preview (protocolo 0.3) e 1.0.0-preview (protocolo 1.0, fora do perfil). A alternativa era
escrever JSON-RPC, Task e Agent Card à mão. A política de retenção e a persistência real ainda não foram
aprovadas (AA001/AG011), então Task store durável não pode guardar dados reais.

## Decisão

1. **SDK 0.3.4-preview** (escolha do usuário). `TaskManager` com `OnMessageReceived` e
   `OnAgentCardQuery`; `MapA2A("/a2a")` com a política `sofia.a2a`; `MapWellKnownAgentCard` público em
   `/.well-known/agent-card.json`. O card não tem segredo. O cliente oficial (`A2AClient`,
   `A2ACardResolver`) é usado nos testes como SOFIA simulada.
2. **Processamento síncrono no `message/send`**: a Task volta `completed` com o Artifact
   `analise-sofia-v1` (ou `failed` com código). Sem streaming nem push; o card anuncia
   `streaming=false`, `pushNotifications=false`. `tasks/get` e `tasks/cancel` existem para a Task já
   final. Uma guarda antes do SDK responde `-32004` (UnsupportedOperation) a `message/stream`,
   `tasks/resubscribe`, configuração de push e `message/send` que tente continuar uma Task.
3. **Task store e idempotência em memória**, limitados por `Sofia:MaxTarefasEmMemoria` e com dono
   (sub + organization_id). Tarefa de outro principal não existe para ele. Mesmo `idSolicitacao` com o
   mesmo digest (SHA-256 do TextPart) reaproveita a Task, inclusive em andamento; digest diferente
   conflita (`IDEMPOTENCIA_CONFLITO`); Task `failed`/`canceled` não é reaproveitada. Reiniciar o processo
   perde as tarefas: aceitável enquanto não houver política de retenção.
4. **Texto SPED (AA003)**: `documentos[].texto` vira bytes ISO-8859-1 sem substituição e entra no mesmo
   `SpedParser` do upload. Caractere fora do Latin-1 (inclusive BOM) falha com `SPED_TEXT_NOT_LATIN1`.
5. **Mapeamento (AA006)**: cada documento é uma execução local da análise de arquivo; ocorrências viram
   achados (`d{n}-{regra}-L{linha}`), contagens e resumo viram `analise`, limitações viram `observacoes`.
   `severidade` fica nula até acordo. Resumo por LLM desligado por padrão (`Sofia:GerarResumo`).
6. **Erros**: solicitação fora do contrato → erro JSON-RPC `InvalidParams` com o código de
   `SofiaContrato` no início da mensagem; falha técnica (auditoria, dependência) → Task `failed` com
   `código: resumo` na mensagem de status; timeout/cancelamento → Task `canceled`, nunca `completed`.
7. Desligado por padrão (`Sofia:Enabled=false`): sem rota `/a2a` nem card.

## Consequências

- Dependência de pacote preview; a troca para 1.0 é nova ADR e nova versão de perfil.
- Instâncias serverless (Vercel) não compartilham tarefas: `tasks/get` em outra instância devolve
  TaskNotFound. Como o `message/send` já devolve a Task final, a SOFIA não depende de `tasks/get`.
- `pesquisar_guia` continua fora do card até AA012.
