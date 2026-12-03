using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Api.Agente.Analise;
using Api.Agente.Infrastructure.Persistence;
using Api.Agente.Tests.Fixtures;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;

namespace Api.Agente.Tests.Integration;

/// <summary>
/// AG025: pesquisa da Api.Agente (Kestrel) → SDK MCP → Api.RAG real em outro processo (JWT, PostgreSQL/PgVector,
/// busca híbrida, contrato 1.0) → gerador sintético. Embeddings e LLM são dublês; nenhum dado sai da máquina.
/// </summary>
public sealed class CrossApiJourneyTests(RealRagServer rag) : IClassFixture<RealRagServer>
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Pergunta respondida com citação real da RAG, resolvida e idêntica; consumo isolado por dono.</summary>
    [Fact, Trait("Category", "Integration")]
    public async Task PesquisaRespondeComCitacaoDaRagReal()
    {
        await using var database = new AgentDatabase();
        await database.StartAsync(Token);
        var llm = new FakeGeradorLlm();
        await using var host = Host(llm, services => services.Configure<AgentDataOptions>(options =>
        {
            var source = database.Options;
            options.ConnectionString = source.ConnectionString; options.PolicyVersion = source.PolicyVersion;
            options.ApprovalReference = source.ApprovalReference; options.AuditDays = source.AuditDays;
            options.ConsumptionDays = source.ConsumptionDays; options.TimeoutSeconds = source.TimeoutSeconds;
        }));
        using var client = Client(host, "synthetic-user");
        var root = await SearchAsync(client, "synthetic-layout");
        Assert.Equal("answered", root.GetProperty("status").GetString());
        var citacao = Assert.Single(root.GetProperty("citations").EnumerateArray());
        Assert.Contains("Synthetic cross-API evidence", citacao.GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.Equal("resposta-v1", llm.Prompts.Single().Version);
        Assert.Contains(RealRagServerPergunta, llm.Prompts.Single().Payload, StringComparison.Ordinal);
        var calls = root.GetProperty("knowledgeCalls").EnumerateArray().ToArray();
        Assert.Equal("BuscarConhecimento", calls[0].GetProperty("operation").GetString());
        Assert.All(calls, call => Assert.Equal("evidence_found", call.GetProperty("status").GetString()));
        var id = root.GetProperty("executionId").GetGuid();
        using (var consumption = await client.GetAsync($"/api/v1/pesquisas/{id}/consumo", Token)) { Assert.Equal(HttpStatusCode.OK, consumption.StatusCode); }
        using var other = Client(host, "other-user");
        using var denied = await other.GetAsync($"/api/v1/pesquisas/{id}/consumo", Token);
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
    }

    /// <summary>Negativos e falhas entre as APIs reais: sem resposta inventada.</summary>
    [Theory, Trait("Category", "Integration")]
    [InlineData("no-documents", "valid", "no_evidence", null, 0, "system")]
    [InlineData("rag-embedding-failure", "valid", "failed", "KNOWLEDGE_REMOTE_FAILURE", 1, "llm")]
    [InlineData("rag-unauthorized", "valid", "failed", "KNOWLEDGE_ACCESS_DENIED", 1, "llm")]
    [InlineData("known", "invented", "failed", "ANSWER_INVALID", 2, "system")]
    [InlineData("known", "insufficient", "no_evidence", null, 1, "system")]
    public async Task FalhasEntreApisReaisNaoInventamResposta(string scenario, string llmScenario, string status, string? code, int llmCalls, string origin)
    {
        var llm = new FakeGeradorLlm(llmScenario);
        await using var host = Host(llm, services => { services.RemoveAll<IAnalysisLedger>(); services.AddSingleton<IAnalysisLedger>(new MemoryAnalysisLedger()); },
            scenario == "rag-unauthorized" ? "synthetic-invalid-token" : null);
        using var client = Client(host, "synthetic-user");
        if (scenario == "rag-embedding-failure") { await rag.SetEmbeddingFailureAsync(true, Token); }
        JsonElement root;
        try { root = await SearchAsync(client, scenario == "no-documents" ? "layout-without-documents" : "synthetic-layout"); }
        finally { if (scenario == "rag-embedding-failure") { await rag.SetEmbeddingFailureAsync(false, Token); } }
        Assert.Equal((status, code), (root.GetProperty("status").GetString(), root.GetProperty("errorCode").GetString()));
        Assert.Equal(JsonValueKind.Null, root.GetProperty("answer").ValueKind);
        Assert.Equal(llmCalls, llm.Calls);
        Assert.Equal(origin, root.GetProperty("errorExplanation").GetProperty("origin").GetString());
    }

    private const string RealRagServerPergunta = "Como informar a abertura do arquivo digital no Registro 0000?";

    private AgentTestHost Host(FakeGeradorLlm llm, Action<IServiceCollection> configure, string? bearer = null)
    {
        var host = new AgentTestHost(rag.Endpoint, services =>
        {
            services.RemoveAll<IGeradorLlm>(); services.AddSingleton<IGeradorLlm>(llm);
            configure(services);
        }, settings: new Dictionary<string, string?>
        {
            ["KnowledgeMcp:AllowUnauthenticatedLoopback"] = "false",
            ["KnowledgeMcp:BearerToken"] = bearer ?? rag.Token
        });
        host.UseKestrel(0);
        return host;
    }

    private static HttpClient Client(AgentTestHost host, string subject)
    {
        var client = host.CreateClient();
        var jwt = new JwtSecurityToken("https://identity.synthetic.invalid", "api-agente-synthetic",
            [new Claim("sub", subject), new Claim("scope", "analysis.search"), new Claim("organization_id", "synthetic-org")],
            DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(5), new SigningCredentials(host.Key, SecurityAlgorithms.HmacSha256));
        client.DefaultRequestHeaders.Authorization = new("Bearer", new JwtSecurityTokenHandler().WriteToken(jwt));
        return client;
    }

    private static async Task<JsonElement> SearchAsync(HttpClient client, string layout)
    {
        using var response = await client.PostAsJsonAsync("/api/v1/pesquisas",
            new { pergunta = RealRagServerPergunta, tipoDocumento = "synthetic-type", versaoLayout = layout }, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        using var json = JsonDocument.Parse(text);
        return json.RootElement.Clone();
    }
}
