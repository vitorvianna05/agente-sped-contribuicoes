using System.ClientModel;
using System.ClientModel.Primitives;
using System.Text.Json;
using Api.Agente.Analise;
using Microsoft.Extensions.Options;
using OpenAI;
using OpenAI.Chat;

namespace Api.Agente.Llm;

/// <summary>Gerador OpenAI com Structured Outputs estrito; sem retries do SDK (MeasuredLlm controla tentativas).</summary>
internal sealed class OpenAiGeradorLlm(IOptions<LlmOptions> configured, IHttpClientFactory clients) : IGeradorLlm
{
    public async Task<LlmResponse> GenerateAsync(LlmPrompt prompt, CancellationToken cancellationToken)
    {
        var options = configured.Value;
        if (string.IsNullOrWhiteSpace(options.ApiKey)) { throw new AnalysisException("LLM_NOT_CONFIGURED"); }
        if (prompt.Payload.Length > options.MaxContextCharacters) { throw new AnalysisException("LLM_CONTEXT_TOO_LARGE"); }
        using var http = clients.CreateClient("OpenAIGerador");
        var client = new ChatClient(options.Model, new ApiKeyCredential(options.ApiKey), new OpenAIClientOptions
        {
            RetryPolicy = new ClientRetryPolicy(0),
            Transport = new HttpClientPipelineTransport(http)
        });
        var response = await client.CompleteChatAsync([new SystemChatMessage(prompt.Instructions), new UserChatMessage(prompt.Payload)],
            new ChatCompletionOptions
            {
                MaxOutputTokenCount = options.MaxOutputTokens,
                ResponseFormat = ChatResponseFormat.CreateJsonSchemaFormat(prompt.SchemaName, BinaryData.FromString(prompt.Schema), jsonSchemaIsStrict: true)
            }, cancellationToken);
        var completion = response.Value;
        // O DTO do SDK usa int: só aceitar contadores realmente presentes no JSON do provedor.
        using var raw = JsonDocument.Parse(response.GetRawResponse().Content.ToString());
        var usage = raw.RootElement.TryGetProperty("usage", out var reported) && reported.ValueKind == JsonValueKind.Object ? reported : default;
        var state = !string.IsNullOrEmpty(completion.Refusal) ? "refused" : completion.FinishReason == ChatFinishReason.Stop ? "succeeded" : "incomplete";
        var text = completion.Content.Count == 1 ? completion.Content[0].Text : null;
        var details = usage.ValueKind == JsonValueKind.Object && usage.TryGetProperty("prompt_tokens_details", out var nested) &&
            nested.ValueKind == JsonValueKind.Object ? nested : default;
        return new LlmResponse(text, Tokens(usage, "prompt_tokens"), Tokens(usage, "completion_tokens"), state, Tokens(details, "cached_tokens"));

        static long? Tokens(JsonElement parent, string name) => parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) &&
            value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var count) && count >= 0 ? count : null;
    }
}

/// <summary>Prompts e schemas versionados embutidos no assembly.</summary>
internal static class LlmPrompts
{
    public const string ResumoVersion = "resumo-v1";
    public const string RespostaVersion = "resposta-v1";
    public const string ErroVersion = "erro-v1";
    private static readonly Lazy<string> ResumoInstrucoes = new(() => Resource("Api.Agente.Resumo.Prompt.v1"));
    private static readonly Lazy<string> ResumoSchema = new(() => Resource("Api.Agente.Resumo.Schema.v1"));
    private static readonly Lazy<string> RespostaInstrucoes = new(() => Resource("Api.Agente.Resposta.Prompt.v1"));
    private static readonly Lazy<string> RespostaSchema = new(() => Resource("Api.Agente.Resposta.Schema.v1"));
    private static readonly Lazy<string> ErroInstrucoes = new(() => Resource("Api.Agente.Erro.Prompt.v1"));
    private static readonly Lazy<string> ErroSchema = new(() => Resource("Api.Agente.Erro.Schema.v1"));

    public static LlmPrompt Resumo(string payload) => new(ResumoVersion, ResumoInstrucoes.Value, "resumo_v1", ResumoSchema.Value, payload);
    public static LlmPrompt Resposta(string payload) => new(RespostaVersion, RespostaInstrucoes.Value, "resposta_v1", RespostaSchema.Value, payload);
    public static LlmPrompt Erro(string payload) => new(ErroVersion, ErroInstrucoes.Value, "erro_v1", ErroSchema.Value, payload);

    private static string Resource(string name)
    {
        using var stream = typeof(LlmPrompts).Assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
