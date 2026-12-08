-- Remove os perfis de processamento: a ingestão usa a configuração vigente (Processing + Embeddings) e cada
-- geração guarda a cópia da configuração com que foi processada. A busca não confere perfil; considera somente
-- gerações do modelo/dimensão atuais. Trocar modelo, dimensão ou segmentação exige reingerir os documentos.
ALTER TABLE rag.generations ADD COLUMN processing_configuration jsonb NULL;
UPDATE rag.generations g
SET processing_configuration = p.definition - 'profileId' - 'queryNormalizationVersion' - 'topK' - 'threshold' - 'evaluationId' - 'adoptionState'
FROM rag.processing_profiles p
WHERE p.profile_id = g.profile_id;
ALTER TABLE rag.generations ALTER COLUMN processing_configuration SET NOT NULL;
ALTER TABLE rag.generations ADD CONSTRAINT generations_processing_configuration_object
    CHECK (jsonb_typeof(processing_configuration) = 'object');

-- Metadados de ingestão não carregam mais profileId (o contrato rejeita campos desconhecidos).
UPDATE rag.document_versions SET metadata = metadata - 'profileId' WHERE metadata ? 'profileId';

ALTER TABLE rag.catalog DROP COLUMN active_profile_id;
ALTER TABLE rag.generations DROP COLUMN profile_id;
DROP TABLE rag.processing_profiles;
