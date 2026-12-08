using System.Security.Cryptography;
using System.Text;
using A2A;
using Api.Agente.A2a.Contracts;
using Api.Agente.Analise;
using Api.Agente.Infrastructure;
using Api.Agente.Validacao;
using Microsoft.Extensions.Options;

namespace Api.Agente.A2a;

/// <summary>
/// AA005/AA006: message/send da SOFIA. Valida a Message (um TextPart com SolicitacaoAnaliseSofia), aplica idempotência,
/// analisa cada documento pelo caso de uso de análise de arquivo (sem HTTP interno) e devolve Task completed com o
/// ResultadoAnaliseSofia em Artifact. Falha técnica impeditiva termina a Task em failed com código não sensível.
/// Texto do documento, pergunta e instruções são dados: nada disso altera regras, permissões ou o fluxo.
/// </summary>
internal sealed partial class SofiaAgente(IHttpContextAccessor acesso, IOptions<SofiaOptions> opcoes, IOptions<AgenteOptions> agente,
    SofiaIdempotencia idempotencia, ILogger<SofiaAgente> logger)
{
    public const string NomeArtifact = "analise-sofia-v1";
    public const string Skill = "analisar_documentos";

    /// <summary>Atribuído depois da construção do TaskManager (dependência circular do SDK).</summary>
    public ITaskManager? Tarefas { get; set; }

    public async Task<A2AResponse> ReceberAsync(MessageSendParams parametros, CancellationToken token)
    {
        var contexto = acesso.HttpContext ?? throw new A2AException("Contexto HTTP ausente.", A2AErrorCode.InternalError);
        var principal = SofiaPrincipal.Chave(contexto) ?? throw new A2AException("Principal ausente.", A2AErrorCode.InvalidRequest);
        var mensagem = parametros?.Message ?? throw Invalido("SOFIA_MENSAGEM_INVALIDA", "params.message é obrigatório.");
        if (mensagem.Role != MessageRole.User || !string.IsNullOrEmpty(mensagem.TaskId) || mensagem.ReferenceTaskIds is { Count: > 0 })
        {
            throw Invalido("SOFIA_MENSAGEM_INVALIDA", "Mensagem deve ter role user e não continuar tarefa existente.");
        }

        if (mensagem.Parts is not [TextPart { Text: { } texto }])
        {
            throw Invalido("SOFIA_MENSAGEM_INVALIDA", "A mensagem deve ter exatamente um TextPart com a SolicitacaoAnaliseSofia.");
        }

        var configuracao = opcoes.Value;
        SolicitacaoAnaliseSofia solicitacao;
        try
        {
            solicitacao = SofiaContrato.LerSolicitacao(texto, configuracao.Limites(agente.Value.Limits.MaxRequestBytes));
        }
        catch (SofiaContratoException excecao)
        {
            SolicitacaoRejeitada(logger, contexto.TraceIdentifier, excecao.Codigo);
            throw Invalido(excecao.Codigo, excecao.Message);
        }

        var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(texto)));
        try
        {
            var (tarefa, reaproveitada) = await idempotencia.ExecutarAsync($"{principal}\n{solicitacao.IdSolicitacao:D}", digest,
                () => ExecutarAsync(solicitacao, mensagem.ContextId, contexto, token));
            SolicitacaoAtendida(logger, contexto.TraceIdentifier, solicitacao.IdExecucao, solicitacao.IdSolicitacao, tarefa.Id, tarefa.Status.State, reaproveitada);
            return tarefa;
        }
        catch (SofiaIdempotenciaException)
        {
            throw Invalido("IDEMPOTENCIA_CONFLITO", "idSolicitacao já usado com outro conteúdo.");
        }
    }

    public Task<AgentCard> CardAsync(string agentUrl, CancellationToken token) => Task.FromResult(SofiaAgentCard.Criar(opcoes.Value));

    private async Task<AgentTask> ExecutarAsync(SolicitacaoAnaliseSofia solicitacao, string? contextId, HttpContext contexto, CancellationToken token)
    {
        var tarefas = Tarefas ?? throw new A2AException("TaskManager não configurado.", A2AErrorCode.InternalError);
        var tarefa = await tarefas.CreateTaskAsync(string.IsNullOrWhiteSpace(contextId) ? Guid.NewGuid().ToString("D") : contextId, Guid.NewGuid().ToString("D"), token);
        await tarefas.UpdateStatusAsync(tarefa.Id, TaskState.Working, null!, false, token);
        var configuracao = opcoes.Value;
        try
        {
            var servico = contexto.RequestServices.GetRequiredService<AnaliseArquivoService>();
            var sub = contexto.User.FindFirst("sub")!.Value;
            var organizacao = contexto.User.FindFirst("organization_id")?.Value;
            var resultados = new List<ResultadoDocumentoSofia>();
            foreach (var documento in solicitacao.Documentos)
            {
                token.ThrowIfCancellationRequested();
                MemoryStream texto;
                try
                {
                    texto = SofiaSpedText.ParaStream(documento.Texto);
                }
                catch (SpedReadException excecao)
                {
                    resultados.Add(new(documento, null, excecao.Code));
                    continue;
                }

                await using (texto)
                {
                    // Execução local por documento; os IDs de negócio da SOFIA não substituem os locais.
                    var identidade = new ExecutionIdentity(Guid.NewGuid(), contexto.TraceIdentifier, sub, organizacao);
                    resultados.Add(new(documento, await servico.AnalisarAsync(texto, configuracao.GerarResumo, identidade, token)));
                }
            }

            var resultado = SofiaResultadoMapper.Mapear(solicitacao, resultados, new AgenteSofia(configuracao.AgentId!, configuracao.AgentName!));
            var json = SofiaContrato.SerializarResultado(resultado, solicitacao, configuracao.AgentId!);
            await tarefas.ReturnArtifactAsync(tarefa.Id, new Artifact
            {
                ArtifactId = Guid.NewGuid().ToString("D"),
                Name = NomeArtifact,
                Parts = [new TextPart { Text = json }]
            }, token);
            await tarefas.UpdateStatusAsync(tarefa.Id, TaskState.Completed, null!, true, token);
        }
        catch (OperationCanceledException)
        {
            // Timeout ou cancelamento nunca viram completed; o retry com o mesmo idSolicitacao executa de novo.
            await Falhar(tarefas, tarefa.Id, TaskState.Canceled, "OPERATION_CANCELLED");
            throw;
        }
        catch (Exception excecao) when (excecao is AnalysisException or SpedReadException or SofiaContratoException)
        {
            var codigo = excecao switch { AnalysisException a => a.Code, SpedReadException s => s.Code, SofiaContratoException c => c.Codigo, _ => "DEPENDENCY_UNAVAILABLE" };
            await Falhar(tarefas, tarefa.Id, TaskState.Failed, codigo);
        }

        return await tarefas.GetTaskAsync(new TaskQueryParams { Id = tarefa.Id }, CancellationToken.None)
            ?? throw new A2AException("Tarefa não encontrada.", A2AErrorCode.TaskNotFound);
    }

    private static Task Falhar(ITaskManager tarefas, string id, TaskState estado, string codigo) =>
        tarefas.UpdateStatusAsync(id, estado, new AgentMessage
        {
            Role = MessageRole.Agent,
            MessageId = Guid.NewGuid().ToString("D"),
            TaskId = id,
            Parts = [new TextPart { Text = $"{codigo}: {CatalogoErros.Explicar(codigo).Summary}" }]
        }, true, CancellationToken.None);

    // Mensagem JSON-RPC com código estável e texto fixo; nunca repete conteúdo recebido.
    private static A2AException Invalido(string codigo, string mensagem) => new($"{codigo}: {mensagem}", A2AErrorCode.InvalidParams);

    [LoggerMessage(Level = LogLevel.Information, Message = "SOFIA rejected correlation={Correlation} code={Code}")]
    private static partial void SolicitacaoRejeitada(ILogger logger, string correlation, string code);

    [LoggerMessage(Level = LogLevel.Information, Message = "SOFIA request correlation={Correlation} execution={IdExecucao} request={IdSolicitacao} task={TaskId} state={State} reused={Reused}")]
    private static partial void SolicitacaoAtendida(ILogger logger, string correlation, Guid idExecucao, Guid idSolicitacao, string taskId, TaskState state, bool reused);
}
