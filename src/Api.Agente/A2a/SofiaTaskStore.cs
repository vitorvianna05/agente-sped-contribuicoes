using A2A;
using Microsoft.Extensions.Options;

namespace Api.Agente.A2a;

/// <summary>Principal autorizado (sub + organização) dono de tarefas e chaves idempotentes.</summary>
internal static class SofiaPrincipal
{
    public static string? Chave(HttpContext? contexto)
    {
        var sub = contexto?.User.FindFirst("sub")?.Value;
        return string.IsNullOrWhiteSpace(sub) ? null : $"{sub}\n{contexto!.User.FindFirst("organization_id")?.Value}";
    }
}

/// <summary>
/// AA004: Task store em memória, limitado e com dono. Tarefa de outro principal é invisível (tasks/get devolve
/// TaskNotFound). Sem push notification. Ao exceder o limite, descarta as tarefas finalizadas mais antigas.
/// Persistência durável fica para depois da política de retenção aprovada.
/// </summary>
internal sealed class SofiaTaskStore(IHttpContextAccessor acesso, IOptions<SofiaOptions> opcoes, TimeProvider relogio) : ITaskStore
{
    private readonly Lock trava = new();
    private readonly Dictionary<string, (AgentTask Tarefa, string Dono)> tarefas = new(StringComparer.Ordinal);
    private readonly LinkedList<string> ordem = new();

    public Task<AgentTask?> GetTaskAsync(string taskId, CancellationToken cancellationToken)
    {
        lock (trava)
        {
            return Task.FromResult(tarefas.TryGetValue(taskId, out var item) && item.Dono == SofiaPrincipal.Chave(acesso.HttpContext) ? item.Tarefa : null);
        }
    }

    public Task SetTaskAsync(AgentTask task, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(task);
        var dono = SofiaPrincipal.Chave(acesso.HttpContext) ?? throw new A2AException("Principal ausente.", A2AErrorCode.InternalError);
        lock (trava)
        {
            if (tarefas.TryGetValue(task.Id, out var existente))
            {
                if (existente.Dono != dono) { throw new A2AException("Tarefa não encontrada.", A2AErrorCode.TaskNotFound); }
                tarefas[task.Id] = (task, dono);
                return Task.CompletedTask;
            }

            Descartar(opcoes.Value.MaxTarefasEmMemoria - 1);
            tarefas[task.Id] = (task, dono);
            ordem.AddLast(task.Id);
        }

        return Task.CompletedTask;
    }

    public Task<AgentTaskStatus> UpdateStatusAsync(string taskId, TaskState status, AgentMessage? message = null, CancellationToken cancellationToken = default)
    {
        lock (trava)
        {
            if (!tarefas.TryGetValue(taskId, out var item) || item.Dono != SofiaPrincipal.Chave(acesso.HttpContext))
            {
                throw new A2AException("Tarefa não encontrada.", A2AErrorCode.TaskNotFound);
            }

            item.Tarefa.Status = new AgentTaskStatus { State = status, Message = message, Timestamp = relogio.GetUtcNow() };
            return Task.FromResult(item.Tarefa.Status);
        }
    }

    public Task<TaskPushNotificationConfig?> GetPushNotificationAsync(string taskId, string notificationConfigId, CancellationToken cancellationToken) =>
        throw new A2AException("Push notification não suportado.", A2AErrorCode.PushNotificationNotSupported);

    public Task SetPushNotificationConfigAsync(TaskPushNotificationConfig pushNotificationConfig, CancellationToken cancellationToken) =>
        throw new A2AException("Push notification não suportado.", A2AErrorCode.PushNotificationNotSupported);

    public Task<IEnumerable<TaskPushNotificationConfig>> GetPushNotificationsAsync(string taskId, CancellationToken cancellationToken) =>
        Task.FromResult(Enumerable.Empty<TaskPushNotificationConfig>());

    internal int Quantidade
    {
        get { lock (trava) { return tarefas.Count; } }
    }

    private void Descartar(int manter)
    {
        var no = ordem.First;
        while (tarefas.Count > manter && no is not null)
        {
            var proximo = no.Next;
            if (Final(tarefas[no.Value].Tarefa.Status.State))
            {
                tarefas.Remove(no.Value);
                ordem.Remove(no);
            }

            no = proximo;
        }

        if (tarefas.Count > manter)
        {
            throw new A2AException("Capacidade de tarefas em andamento esgotada; tente novamente.", A2AErrorCode.InternalError);
        }
    }

    internal static bool Final(TaskState estado) => estado is TaskState.Completed or TaskState.Failed or TaskState.Canceled or TaskState.Rejected;
}

/// <summary>Conflito de idempotência: mesmo idSolicitacao com payload diferente.</summary>
internal sealed class SofiaIdempotenciaException() : Exception("IDEMPOTENCIA_CONFLITO");

/// <summary>
/// AA004: idempotência por (principal, idSolicitacao). Mesmo digest reaproveita a tarefa (inclusive em andamento);
/// digest diferente conflita. Tarefa failed/canceled não é reaproveitada: o retry executa de novo.
/// </summary>
internal sealed class SofiaIdempotencia(IOptions<SofiaOptions> opcoes)
{
    private readonly Lock trava = new();
    private readonly Dictionary<string, (string Digest, Task<AgentTask> Execucao)> entradas = new(StringComparer.Ordinal);
    private readonly LinkedList<string> ordem = new();

    public async Task<(AgentTask Tarefa, bool Reaproveitada)> ExecutarAsync(string chave, string digest, Func<Task<AgentTask>> executar)
    {
        TaskCompletionSource<AgentTask>? nova = null;
        Task<AgentTask>? emCurso = null;
        lock (trava)
        {
            if (entradas.TryGetValue(chave, out var existente))
            {
                if (!string.Equals(existente.Digest, digest, StringComparison.Ordinal)) { throw new SofiaIdempotenciaException(); }
                if (!existente.Execucao.IsCompleted || existente.Execucao.IsCompletedSuccessfully && Reaproveitavel(existente.Execucao.Result))
                {
                    emCurso = existente.Execucao;
                }
                else
                {
                    Remover(chave);
                }
            }

            if (emCurso is null)
            {
                nova = new TaskCompletionSource<AgentTask>(TaskCreationOptions.RunContinuationsAsynchronously);
                Descartar(opcoes.Value.MaxTarefasEmMemoria - 1);
                entradas[chave] = (digest, nova.Task);
                ordem.AddLast(chave);
            }
        }

        if (emCurso is not null)
        {
            return (await emCurso, true);
        }

        try
        {
            var tarefa = await executar();
            nova!.SetResult(tarefa);
            return (tarefa, false);
        }
        catch (Exception excecao)
        {
            lock (trava) { Remover(chave); }
            nova!.SetException(excecao);
            // Quem aguardava a mesma chave recebe a mesma falha; a exceção do TCS fica observada.
            _ = nova.Task.Exception;
            throw;
        }
    }

    private static bool Reaproveitavel(AgentTask tarefa) => tarefa.Status.State is not (TaskState.Failed or TaskState.Canceled);

    private void Remover(string chave)
    {
        if (entradas.Remove(chave)) { ordem.Remove(chave); }
    }

    private void Descartar(int manter)
    {
        var no = ordem.First;
        while (entradas.Count > manter && no is not null)
        {
            var proximo = no.Next;
            if (entradas[no.Value].Execucao.IsCompleted)
            {
                entradas.Remove(no.Value);
                ordem.Remove(no);
            }

            no = proximo;
        }
    }
}
