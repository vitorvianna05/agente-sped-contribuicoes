# ADR 0013: Remoção dos perfis de processamento

Data: 2026-12-08. Status: aceito. Responsável: Vitor Vianna. Substitui a parte de perfis das ADRs 0007 e 0009.
Atualiza a ADR 0012: `Threshold` e `TopK` passam para `Retrieval`.

## Contexto

O perfil de processamento (`Processing:Profiles[]`, `Retrieval:AdoptedProfileId`) era uma entidade
com UUID. Ele agrupava extração, normalização, segmentação, modelo e dimensão do embedding, `TopK`
e `Threshold`. Cada ingestão gravava a definição em `rag.processing_profiles`, e cada busca a
conferia com `RequireProfileAsync`. Se o UUID não existisse no banco ou a definição divergisse,
a consulta falhava com `PROFILE_INCOMPATIBLE`.

Na prática, isso só criou atrito. Apontar a Api.RAG local para o banco Neon, que tinha sido
ingerido com outro UUID, fez toda pergunta da Api.Agente falhar com
`KNOWLEDGE_REMOTE_FAILURE`, e o motivo não aparecia na resposta. O projeto não tem login próprio
nem multiusuário, e as permissões ficam com a SOFIA. O perfil não isolava nada. Ele só obrigava
a manter UUID e definição iguais entre configuração e banco.

## Decisão

1. Não há mais perfis. A configuração vigente vem de:
   - `Processing:Segmenter`, `NormalizationVersion`, `ChunkTokens` e `OverlapTokens`. Os padrões
     são `record-sections`, `repeated-lines-v1`, 400 e 50.
   - `Processing:ExtractorVersion` e `TokenizerVersion`, cada um com um único valor aceito.
   - `Embeddings:Provider`, `Model` e `Dimensions`. A métrica é sempre cosseno.

   Essa configuração é o registro `ConfiguracaoProcessamento`, validado no startup.
2. `Retrieval:TopK` (padrão 5) e `Retrieval:Threshold` (ausente = sem corte) são parâmetros da
   consulta. Mudá-los não exige reingestão.
3. A migração `0011_remove_processing_profiles.sql`:
   - copia para cada geração a configuração com que ela foi processada
     (`rag.generations.processing_configuration`, jsonb);
   - remove `generations.profile_id`, `catalog.active_profile_id` e a tabela
     `rag.processing_profiles`;
   - tira `profileId` dos metadados já gravados.
4. Ingestão:
   - Os metadados não têm mais `profileId`. Enviar o campo é rejeitado como propriedade
     desconhecida (400 `INVALID_METADATA`).
   - Um reenvio do mesmo documento com a mesma configuração reaproveita a geração.
   - Com outra configuração (modelo, dimensão ou segmentação), o reenvio cria uma nova geração e
     a publica. **Reingerir é reenviar o PDF.**
   - O worker usa a cópia da configuração gravada na geração.
5. Busca:
   - Usa a configuração atual para gerar o vetor da consulta.
   - Não confere nada no banco antes de buscar.
   - Considera só gerações cujo `embeddingModel` e `embeddingDimensions` coincidem com os atuais.
     Assim, vetores de espaços diferentes nunca são comparados nem geram erro de dimensão.
6. Erros:
   - `PROFILE_INCOMPATIBLE` deixa de existir.
   - Configuração inválida é `PROCESSING_CONFIGURATION_INVALID`, recusada no startup.
   - Um vetor com dimensão errada ou valores inválidos vindo do provedor é `EMBEDDING_INCOMPATIBLE`.

## Consequências

- Funciona enquanto ninguém trocar o modelo, a dimensão ou a segmentação. Depois de uma troca é
  preciso **reenviar os PDFs**. Até isso acontecer, a busca devolve `insufficient_evidence`
  (`NO_ELIGIBLE_EVIDENCE`), não um erro técnico.
- Bancos já ingeridos com o mesmo modelo e dimensão voltam a responder sem reingestão, seja
  qual for o UUID antigo do perfil.
- Mudar só a segmentação não exclui gerações antigas da busca: os vetores são do mesmo espaço. A
  geração nova passa a valer quando o PDF for reenviado.
- `rag.catalog` continua sem uso, agora sem a coluna de perfil.
