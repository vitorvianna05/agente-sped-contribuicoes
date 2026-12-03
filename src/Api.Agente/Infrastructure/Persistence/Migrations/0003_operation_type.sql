ALTER TABLE agente.executions ADD COLUMN operation_type text NOT NULL DEFAULT 'analise'
    CHECK (operation_type IN ('analise','pesquisa'));
ALTER TABLE agente.executions DROP CONSTRAINT executions_state_check;
ALTER TABLE agente.executions ADD CONSTRAINT executions_state_check
    CHECK (state IN ('running','completed','partial','failed','unsupported','cancelled','answered','no_evidence','invalid_context'));
