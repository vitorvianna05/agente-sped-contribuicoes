using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Api.Agente.Analise;
using Api.Agente.Infrastructure.Persistence;
using Api.Agente.Tests.Fixtures;
using Api.Agente.Validacao;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Npgsql;

namespace Api.Agente.Tests.Integration;

/// <summary>AG025: REST real + PostgreSQL próprio; análise sem RAG e pesquisa com SDK MCP em outro processo; gerador sintético.</summary>
public sealed class AnalysisJourneyTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Análise persiste execução/consumo do resumo; consumo é isolado por dono e por tipo de execução.</summary>
    [Fact, Trait("Category", "Integration")]
    public async Task AnaliseComPostgresRegistraConsumoIsolado()
    {
        await using var database = new AgentDatabase();
        await database.StartAsync(Token);
        var llm = new FakeGeradorLlm();
        await using var host = Host(new Uri("http://127.0.0.1:1/mcp"), llm, services => services.Configure<AgentDataOptions>(options => Copy(database.Options, options)));
        using var client = Client(host, "synthetic-user", "synthetic-org");
        using var response = await PostSample(client);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token));
        Assert.Equal("completed", json.RootElement.GetProperty("status").GetString());
        var id = json.RootElement.GetProperty("executionId").GetGuid();
        using (var consumption = await client.GetAsync($"/api/v1/analises/{id}/consumo", Token))
        {
            Assert.Equal(HttpStatusCode.OK, consumption.StatusCode);
            using var usage = JsonDocument.Parse(await consumption.Content.ReadAsStringAsync(Token));
            Assert.Equal(("resumo-v1", "analise"), (usage.RootElement.GetProperty("attempts")[0].GetProperty("promptVersion").GetString(), usage.RootElement.GetProperty("operationType").GetString()));
        }
        using (var wrongType = await Client(host, "synthetic-user", "synthetic-org", "analysis.search").GetAsync($"/api/v1/pesquisas/{id}/consumo", Token))
        { Assert.Equal(HttpStatusCode.NotFound, wrongType.StatusCode); }
        using (var otherUser = await Client(host, "other-user", "synthetic-org").GetAsync($"/api/v1/analises/{id}/consumo", Token))
        { Assert.Equal(HttpStatusCode.NotFound, otherUser.StatusCode); }
        await using var connection = new NpgsqlConnection(database.Options.ConnectionString);
        await connection.OpenAsync(Token);
        await using var command = new NpgsqlCommand("SELECT operation_type||'/'||state FROM agente.executions WHERE execution_id=@id", connection);
        command.Parameters.AddWithValue("id", id);
        Assert.Equal("analise/completed", await command.ExecuteScalarAsync(Token));
    }

    /// <summary>Pesquisa com servidor MCP separado: resposta citando a referência resolvida e chamadas MCP persistidas.</summary>
    [Fact, Trait("Category", "Integration")]
    public async Task PesquisaComMcpSeparadoCitaReferenciaResolvida()
    {
        await using var database = new AgentDatabase();
        await database.StartAsync(Token);
        await using var server = await KnowledgeServerProcess.StartAsync("journey", Token);
        await using var host = Host(server.Endpoint, new FakeGeradorLlm(), services => services.Configure<AgentDataOptions>(options => Copy(database.Options, options)));
        using var client = Client(host, "synthetic-user", "synthetic-org", "analysis.search");
        var root = await Search(client);
        Assert.Equal("answered", root.GetProperty("status").GetString());
        Assert.Equal(Guid.Parse("77777777-7777-7777-7777-777777777777"), Assert.Single(root.GetProperty("citations").EnumerateArray()).GetProperty("referenceId").GetGuid());
        Assert.All(root.GetProperty("knowledgeCalls").EnumerateArray(), trace => Assert.Equal("server-correlation", trace.GetProperty("remoteCorrelationId").GetString()));
        await using var connection = new NpgsqlConnection(database.Options.ConnectionString);
        await connection.OpenAsync(Token);
        await using var command = new NpgsqlCommand("SELECT operation_type||'/'||state||'/'||jsonb_array_length(knowledge_calls) FROM agente.executions WHERE execution_id=@id", connection);
        command.Parameters.AddWithValue("id", root.GetProperty("executionId").GetGuid());
        Assert.Equal("pesquisa/answered/2", await command.ExecuteScalarAsync(Token));
    }

    /// <summary>
    /// Falhas do MCP, referência errada, ausência de evidência e falhas do gerador nunca produzem resposta; todas trazem explicação
    /// estruturada (IA para falhas do conhecimento, catálogo para sem evidência e falhas do próprio gerador).
    /// </summary>
    [Theory, Trait("Category", "Integration")]
    [InlineData("empty", "valid", "no_evidence", null, 0, "system")]
    [InlineData("remote_failure", "valid", "failed", "KNOWLEDGE_REMOTE_FAILURE", 1, "llm")]
    [InlineData("wrong_reference", "valid", "failed", "KNOWLEDGE_RESPONSE_INVALID", 1, "llm")]
    [InlineData("journey", "invented", "failed", "ANSWER_INVALID", 2, "system")]
    [InlineData("journey", "refusal", "failed", "LLM_REFUSED", 1, "system")]
    public async Task FalhasDaPesquisaNaoProduzemResposta(string scenario, string llmScenario, string status, string? code, int calls, string origin)
    {
        await using var server = await KnowledgeServerProcess.StartAsync(scenario, Token);
        var llm = new FakeGeradorLlm(llmScenario);
        await using var host = Host(server.Endpoint, llm, services => { services.RemoveAll<IAnalysisLedger>(); services.AddSingleton<IAnalysisLedger>(new MemoryAnalysisLedger()); });
        var root = await Search(Client(host, "synthetic-user", "synthetic-org", "analysis.search"));
        Assert.Equal((status, code), (root.GetProperty("status").GetString(), root.GetProperty("errorCode").GetString()));
        Assert.Equal(JsonValueKind.Null, root.GetProperty("answer").ValueKind);
        Assert.Equal(calls, llm.Calls);
        var explanation = root.GetProperty("errorExplanation");
        Assert.Equal((code ?? "NO_EVIDENCE", origin), (explanation.GetProperty("code").GetString(), explanation.GetProperty("origin").GetString()));
        Assert.NotEmpty(explanation.GetProperty("steps").EnumerateArray());
    }

    /// <summary>Análise não depende do MCP: endpoint inválido não afeta o resultado.</summary>
    [Fact, Trait("Category", "Integration")]
    public async Task AnaliseNaoDependeDoMcp()
    {
        await using var host = Host(new Uri("http://127.0.0.1:1/mcp"), new FakeGeradorLlm(), services => { services.RemoveAll<IAnalysisLedger>(); services.AddSingleton<IAnalysisLedger>(new MemoryAnalysisLedger()); });
        using var response = await PostSample(Client(host, "synthetic-user", "synthetic-org"));
        Assert.Contains("\"status\":\"completed\"", await response.Content.ReadAsStringAsync(Token), StringComparison.Ordinal);
    }

    /// <summary>Sem política/conexão de auditoria os dois endpoints respondem 503, antes de RAG ou LLM.</summary>
    [Fact, Trait("Category", "Integration")]
    public async Task SemPoliticaDeDadosNenhumEndpointExecuta()
    {
        var llm = new FakeGeradorLlm();
        await using var host = Host(new Uri("http://127.0.0.1:1/mcp"), llm, _ => { });
        using var analysis = await PostSample(Client(host, "synthetic-user", "synthetic-org"));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, analysis.StatusCode);
        Assert.Contains("AUDIT_NOT_CONFIGURED", await analysis.Content.ReadAsStringAsync(Token), StringComparison.Ordinal);
        using var search = await Client(host, "synthetic-user", "synthetic-org", "analysis.search").PostAsJsonAsync("/api/v1/pesquisas", new { pergunta = "x", tipoDocumento = "synthetic-type", versaoLayout = "synthetic-layout" }, Token);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, search.StatusCode);
        Assert.Equal(0, llm.Calls);
    }

    private static AgentTestHost Host(Uri endpoint, FakeGeradorLlm llm, Action<IServiceCollection> configure)
    {
        var host = new AgentTestHost(endpoint, services =>
        {
            services.RemoveAll<IGeradorLlm>(); services.AddSingleton<IGeradorLlm>(llm);
            services.Configure<LayoutPolicyOptions>(options => options.Profiles = AnalysisFixtures.Layouts.Profiles);
            configure(services);
        });
        host.UseKestrel(0);
        return host;
    }

    private static async Task<HttpResponseMessage> PostSample(HttpClient client)
    {
        using var content = new ByteArrayContent(AnalysisFixtures.Sample);
        content.Headers.ContentType = MediaTypeHeaderValue.Parse("text/plain; charset=iso-8859-1");
        return await client.PostAsync("/api/v1/analises", content, Token);
    }

    private static async Task<JsonElement> Search(HttpClient client)
    {
        using var response = await client.PostAsJsonAsync("/api/v1/pesquisas",
            new { pergunta = "Como informar o período no registro 0000?", tipoDocumento = "synthetic-type", versaoLayout = "synthetic-layout" }, Token);
        var text = await response.Content.ReadAsStringAsync(Token);
        Assert.True(response.StatusCode == HttpStatusCode.OK, text);
        using var json = JsonDocument.Parse(text);
        return json.RootElement.Clone();
    }

    private static HttpClient Client(AgentTestHost host, string subject, string organization, string scope = "analysis.execute")
    {
        var client = host.CreateClient();
        var jwt = new JwtSecurityToken("https://identity.synthetic.invalid", "api-agente-synthetic",
            [new Claim("sub", subject), new Claim("scope", scope), new Claim("organization_id", organization)],
            DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(5), new SigningCredentials(host.Key, SecurityAlgorithms.HmacSha256));
        client.DefaultRequestHeaders.Authorization = new("Bearer", new JwtSecurityTokenHandler().WriteToken(jwt));
        return client;
    }

    private static void Copy(AgentDataOptions source, AgentDataOptions target)
    {
        target.ConnectionString = source.ConnectionString; target.PolicyVersion = source.PolicyVersion;
        target.ApprovalReference = source.ApprovalReference; target.AuditDays = source.AuditDays;
        target.ConsumptionDays = source.ConsumptionDays; target.TimeoutSeconds = source.TimeoutSeconds;
    }
}
