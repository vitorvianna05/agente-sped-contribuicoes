using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text.Json;
using A2A;
using Api.Agente.A2a.Contracts;

namespace Api.Agente.Tests.Fixtures;

/// <summary>Agente no registry da SOFIA simulada: card, endpoint esperado (whitelist) e credencial de serviço.</summary>
internal sealed record AgenteRegistrado(string IdAgente, string BaseCard, string Endpoint, string Token);

internal sealed record PedidoSofia(AgenteRegistrado[] Agentes, DocumentoSofia[] Documentos, string Pergunta);

/// <summary>Resultado por agente como a SOFIA o agrega: sucesso com o resultado original ou falha técnica isolada.</summary>
internal sealed record RespostaAgente(string IdAgente, string Estado, string? Codigo, Guid IdSolicitacao, string? TaskId,
    bool ReplayMesmaTarefa, ResultadoAnaliseSofia? Resultado);

internal sealed record ExecucaoSofia(Guid IdExecucao, RespostaAgente[] Agentes);

/// <summary>
/// AA008: SOFIA simulada em processo separado. Descobre cada agente pelo Agent Card, confere a URL contra o registry
/// (sem SSRF), envia message/send pelo cliente oficial A2A, extrai o Artifact, valida o contrato e repete a chamada
/// para conferir a idempotência. Falha de um agente não derruba os demais. Não registra conteúdo em log.
/// </summary>
internal static class SofiaClientProcess
{
    // Envelope entre processos (não é o contrato SOFIA): nulos são escritos para os records lerem de volta.
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task<ExecucaoSofia> RunAsync(PedidoSofia pedido, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add(typeof(SofiaClientProcess).Assembly.Location);
        start.ArgumentList.Add("--sofia-client");
        ChildProcessEnvironment.Minimize(start);
        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync(CancellationToken.None);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(90));
        try
        {
            await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(pedido, Json).AsMemory(), deadline.Token);
            process.StandardInput.Close();
            var linha = await process.StandardOutput.ReadLineAsync(deadline.Token);
            await process.WaitForExitAsync(deadline.Token);
            if (process.ExitCode != 0 || linha is null)
            {
                throw new InvalidOperationException($"SOFIA simulada falhou (exit {process.ExitCode}): {await error}");
            }

            return JsonSerializer.Deserialize<ExecucaoSofia>(linha, Json)!;
        }
        finally
        {
            if (!process.HasExited) { process.Kill(entireProcessTree: true); }
        }
    }

    public static async Task<int> RunChildAsync()
    {
        var pedido = JsonSerializer.Deserialize<PedidoSofia>(await Console.In.ReadLineAsync() ?? "", Json)!;
        var idExecucao = Guid.NewGuid();
        using var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(30) };
        // Despacho paralelo; cada agente tem idSolicitacao próprio e falha isolada.
        var respostas = await Task.WhenAll(pedido.Agentes.Select(agente => ChamarAsync(http, agente, pedido, idExecucao)));
        await Console.Out.WriteLineAsync(JsonSerializer.Serialize(new ExecucaoSofia(idExecucao, respostas), Json));
        return 0;
    }

    private static async Task<RespostaAgente> ChamarAsync(HttpClient http, AgenteRegistrado agente, PedidoSofia pedido, Guid idExecucao)
    {
        var solicitacao = new SolicitacaoAnaliseSofia(SofiaContrato.Versao, idExecucao, Guid.NewGuid(), new("Usuário Sintético"), pedido.Pergunta, pedido.Documentos);
        RespostaAgente Falha(string codigo, string? tarefa = null) => new(agente.IdAgente, "falha", codigo, solicitacao.IdSolicitacao, tarefa, false, null);
        AgentCard card;
        try
        {
            card = await new A2ACardResolver(new Uri(agente.BaseCard), http).GetAgentCardAsync();
        }
        catch (Exception excecao) when (excecao is HttpRequestException or A2AException or TaskCanceledException)
        {
            return Falha("AGENTE_INDISPONIVEL");
        }

        // Whitelist: o endpoint RPC é o do card, mas só se coincidir com o registrado; perfil e skill conferidos.
        if (!string.Equals(card.Url, agente.Endpoint, StringComparison.Ordinal) || card.PreferredTransport != AgentTransport.JsonRpc ||
            card.ProtocolVersion?.StartsWith("0.3", StringComparison.Ordinal) != true || card.Skills.All(skill => skill.Id != "analisar_documentos"))
        {
            return Falha("CARD_NAO_CONFIAVEL");
        }

        using var requisicao = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(30) };
        requisicao.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", agente.Token);
        var cliente = new A2AClient(new Uri(card.Url), requisicao);
        var texto = JsonSerializer.Serialize(solicitacao, SofiaContrato.JsonOptions);
        AgentTask tarefa;
        try
        {
            tarefa = await EnviarAsync(cliente, texto);
        }
        catch (HttpRequestException excecao) when (excecao.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden)
        {
            return Falha("ACESSO_NEGADO");
        }
        catch (Exception excecao) when (excecao is HttpRequestException or A2AException or TaskCanceledException or InvalidOperationException)
        {
            return Falha("FALHA_PROTOCOLO");
        }

        if (tarefa.Status.State != TaskState.Completed)
        {
            return Falha("TAREFA_" + tarefa.Status.State.ToString().ToUpperInvariant(), tarefa.Id);
        }

        ResultadoAnaliseSofia resultado;
        try
        {
            var artifact = tarefa.Artifacts?.SingleOrDefault(item => item.Name == "analise-sofia-v1") ?? throw new InvalidOperationException();
            resultado = SofiaContrato.LerResultado(artifact.Parts.OfType<TextPart>().Single().Text, solicitacao, agente.IdAgente);
        }
        catch (Exception excecao) when (excecao is InvalidOperationException or SofiaContratoException)
        {
            return Falha("RESULTADO_INVALIDO", tarefa.Id);
        }

        // Retry da mesma chamada reutiliza idSolicitacao e deve devolver a mesma Task.
        var replay = await EnviarAsync(cliente, texto);
        return new(agente.IdAgente, "sucesso", null, solicitacao.IdSolicitacao, tarefa.Id, replay.Id == tarefa.Id, resultado);
    }

    private static async Task<AgentTask> EnviarAsync(A2AClient cliente, string texto)
    {
        var resposta = await cliente.SendMessageAsync(new MessageSendParams
        {
            Message = new AgentMessage { Role = MessageRole.User, MessageId = Guid.NewGuid().ToString("D"), Parts = [new TextPart { Text = texto }] }
        });
        var tarefa = resposta as AgentTask ?? throw new InvalidOperationException("Resposta sem Task.");
        // Task ainda não final: acompanhar por tasks/get, com limite.
        for (var tentativa = 0; tentativa < 20 && tarefa.Status.State is TaskState.Submitted or TaskState.Working; tentativa++)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(250));
            tarefa = await cliente.GetTaskAsync(tarefa.Id);
        }

        return tarefa;
    }
}
