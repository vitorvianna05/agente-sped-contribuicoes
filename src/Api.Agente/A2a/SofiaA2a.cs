using System.Text.Json;
using A2A;
using A2A.AspNetCore;
using Microsoft.Extensions.Options;

namespace Api.Agente.A2a;

/// <summary>Registro e rotas do servidor A2A da SOFIA (SDK A2A 0.3.4-preview, perfil JSON-RPC 0.3.x).</summary>
internal static class SofiaA2a
{
    // Somente o que o Agent Card anuncia. message/stream, resubscribe e push ficam fora.
    private static readonly string[] Metodos = [A2AMethods.MessageSend, A2AMethods.TaskGet, A2AMethods.TaskCancel];

    public static IServiceCollection AddSofiaA2a(this IServiceCollection services)
    {
        services.AddOptions<SofiaOptions>().BindConfiguration(SofiaOptions.Section).ValidateOnStart();
        services.AddSingleton<IValidateOptions<SofiaOptions>, SofiaOptionsValidator>();
        services.AddHttpContextAccessor();
        services.AddSingleton<SofiaTaskStore>();
        services.AddSingleton<SofiaIdempotencia>();
        services.AddSingleton<SofiaAgente>();
        services.AddSingleton<ITaskManager>(provider =>
        {
            var agente = provider.GetRequiredService<SofiaAgente>();
            var tarefas = new TaskManager(taskStore: provider.GetRequiredService<SofiaTaskStore>())
            {
                OnMessageReceived = agente.ReceberAsync,
                OnAgentCardQuery = agente.CardAsync
            };
            agente.Tarefas = tarefas;
            return tarefas;
        });
        return services;
    }

    /// <summary>Mapeia /a2a (JSON-RPC, escopo sofia.a2a) e /.well-known/agent-card.json (público, sem segredos) se Sofia:Enabled.</summary>
    public static void MapSofiaA2a(this WebApplication app)
    {
        if (!app.Services.GetRequiredService<IOptions<SofiaOptions>>().Value.Enabled) { return; }
        var tarefas = app.Services.GetRequiredService<ITaskManager>();
        app.MapA2A(tarefas, SofiaOptions.Rota).RequireAuthorization(SofiaOptions.Permissao);
        app.MapWellKnownAgentCard(tarefas, SofiaOptions.Rota).AllowAnonymous();
    }

    /// <summary>Guarda JSON-RPC antes do SDK: métodos não anunciados e continuação de tarefa recebem erro do protocolo.</summary>
    public static void UseSofiaA2aGuard(this WebApplication app)
    {
        if (!app.Services.GetRequiredService<IOptions<SofiaOptions>>().Value.Enabled) { return; }
        app.UseWhen(context => HttpMethods.IsPost(context.Request.Method) && context.Request.Path.Equals(SofiaOptions.Rota, StringComparison.Ordinal),
            ramo => ramo.Use(async (context, next) =>
            {
                context.Request.EnableBuffering();
                var recusa = await RecusarAsync(context.Request.Body, context.RequestAborted);
                context.Request.Body.Position = 0;
                if (recusa is { } erro)
                {
                    context.Response.ContentType = "application/json";
                    await context.Response.WriteAsync(JsonSerializer.Serialize(new
                    {
                        jsonrpc = "2.0",
                        id = erro.Id,
                        error = new { code = (int)A2AErrorCode.UnsupportedOperation, message = erro.Mensagem }
                    }), context.RequestAborted);
                    return;
                }

                await next(context);
            }));
    }

    private static async Task<(object? Id, string Mensagem)?> RecusarAsync(Stream corpo, CancellationToken token)
    {
        JsonDocument documento;
        try
        {
            documento = await JsonDocument.ParseAsync(corpo, cancellationToken: token);
        }
        catch (JsonException)
        {
            return null; // O SDK responde ParseError.
        }

        using (documento)
        {
            var raiz = documento.RootElement;
            if (raiz.ValueKind != JsonValueKind.Object || !raiz.TryGetProperty("method", out var metodo) || metodo.ValueKind != JsonValueKind.String)
            {
                return null; // InvalidRequest fica com o SDK.
            }

            object? id = raiz.TryGetProperty("id", out var valor) ? valor.ValueKind switch
            {
                JsonValueKind.String => valor.GetString(),
                JsonValueKind.Number => valor.GetInt64(),
                _ => null
            } : null;
            var nome = metodo.GetString();
            if (!Metodos.Contains(nome, StringComparer.Ordinal))
            {
                return (id, "Método não suportado por este agente (sem streaming nem push notification).");
            }

            if (nome == A2AMethods.MessageSend && raiz.TryGetProperty("params", out var parametros) && parametros.ValueKind == JsonValueKind.Object &&
                parametros.TryGetProperty("message", out var mensagem) && mensagem.ValueKind == JsonValueKind.Object &&
                mensagem.TryGetProperty("taskId", out var tarefa) && tarefa.ValueKind != JsonValueKind.Null)
            {
                return (id, "Continuação de tarefa existente não é suportada; envie nova solicitação.");
            }

            return null;
        }
    }
}
