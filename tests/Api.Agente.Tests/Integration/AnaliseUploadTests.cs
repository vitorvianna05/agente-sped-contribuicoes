using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Api.Agente.Analise;
using Api.Agente.Llm;
using Api.Agente.Tests.Fixtures;
using Api.Agente.Validacao;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;

namespace Api.Agente.Tests.Integration;

/// <summary>Contrato HTTP de upload da análise 2.1 (Kestrel real), sem RAG, com ledger em memória e gerador sintético.</summary>
public sealed class AnaliseUploadTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private const string Path = "/api/v1/analises";

    /// <summary>Permissão de execução é obrigatória; o exemplo íntegro volta completed, sem ocorrências e com resumo.</summary>
    [Fact, Trait("Category", "Integration")]
    public async Task AnaliseExigePermissaoEDevolveContrato20()
    {
        var llm = new FakeGeradorLlm();
        await using var host = Host(new MemoryAnalysisLedger(), llm);
        using var client = host.CreateClient();
        using (var anonymous = await SendAsync(client, AnalysisFixtures.Sample)) { Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode); }
        Authenticate(client, host, "analysis.search");
        using (var forbidden = await SendAsync(client, AnalysisFixtures.Sample)) { Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode); }
        Authenticate(client, host, "analysis.execute");
        using var response = await SendAsync(client, AnalysisFixtures.Sample);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token));
        var root = json.RootElement;
        Assert.Equal(("2.1", "completed"), (root.GetProperty("contractVersion").GetString(), root.GetProperty("status").GetString()));
        Assert.Equal(0, root.GetProperty("findings").GetArrayLength());
        Assert.Equal(39, root.GetProperty("rules").GetProperty("executed").GetArrayLength());
        Assert.Equal(JsonValueKind.Object, root.GetProperty("summary").ValueKind);
        Assert.True(root.GetProperty("humanReviewRequired").GetBoolean());
        Assert.Equal(1, llm.Calls);
    }

    /// <summary>Ocorrência traz regra, severidade, categoria, localização, esperado/encontrado e fonte.</summary>
    [Fact, Trait("Category", "Integration")]
    public async Task OcorrenciaLocalizadaComFonte()
    {
        await using var host = Host(new MemoryAnalysisLedger(), new FakeGeradorLlm());
        using var client = host.CreateClient();
        Authenticate(client, host, "analysis.execute");
        using var response = await SendAsync(client, AnalysisFixtures.Mutate("M205:VL_DEBITO=80,00"), query: "?resumo=false");
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token));
        var ocorrencia = Assert.Single(json.RootElement.GetProperty("findings").EnumerateArray());
        Assert.Equal(("EFD.APU.006", "erro", "apuracao", "M205", "VL_DEBITO"), (ocorrencia.GetProperty("ruleCode").GetString(), ocorrencia.GetProperty("severity").GetString(),
            ocorrencia.GetProperty("category").GetString(), ocorrencia.GetProperty("record").GetString(), ocorrencia.GetProperty("field").GetString()));
        Assert.Equal(("82,50", "80,00"), (ocorrencia.GetProperty("expected").GetString(), ocorrencia.GetProperty("found").GetString()));
        Assert.Contains("Guia Prático", ocorrencia.GetProperty("source").GetString()!, StringComparison.Ordinal);
        Assert.Equal(JsonValueKind.Null, json.RootElement.GetProperty("summary").ValueKind);
    }

    /// <summary>
    /// Charset incompatível e tamanho excedido falham antes (ProblemDetails); arquivo vazio e linha longa viram failed com o código do leitor.
    /// Em todos, o chamador autenticado recebe errorExplanation gerada pelo prompt erro-v1, sem resumo.
    /// </summary>
    [Theory, Trait("Category", "Integration")]
    [InlineData("charset", 415, "ENCODING_NOT_SUPPORTED")]
    [InlineData("size", 413, "REQUEST_TOO_LARGE")]
    [InlineData("empty", 200, "SPED_FILE_EMPTY")]
    [InlineData("line", 200, "SPED_LINE_TOO_LONG")]
    public async Task UploadInvalidoNuncaViraSucesso(string scenario, int status, string code)
    {
        var llm = new FakeGeradorLlm();
        await using var host = Host(new MemoryAnalysisLedger(), llm);
        using var client = host.CreateClient();
        Authenticate(client, host, "analysis.execute");
        var body = scenario switch { "empty" => [], "size" => new byte[30000], "line" => Encoding.Latin1.GetBytes(new string('x', 600)), _ => AnalysisFixtures.Sample };
        using var response = await SendAsync(client, body, scenario == "charset" ? "text/plain; charset=utf-8" : "application/octet-stream");
        Assert.Equal(status, (int)response.StatusCode);
        var text = await response.Content.ReadAsStringAsync(Token);
        Assert.Contains(code, text, StringComparison.Ordinal);
        Assert.Contains("correlationId", text, StringComparison.Ordinal);
        if (status == 200) { Assert.Contains("\"status\":\"failed\"", text, StringComparison.Ordinal); }
        using var json = JsonDocument.Parse(text);
        var explanation = json.RootElement.GetProperty("errorExplanation");
        Assert.Equal((code, "llm"), (explanation.GetProperty("code").GetString(), explanation.GetProperty("origin").GetString()));
        Assert.Equal(LlmPrompts.ErroVersion, Assert.Single(llm.Prompts).Version);
    }

    /// <summary>Sem autenticação (401 ou 413 anônimo) não há explicação nem chamada ao LLM; sem escopo da rota a explicação vem do catálogo.</summary>
    [Fact, Trait("Category", "Integration")]
    public async Task ExplicacaoExigeChamadorAutenticado()
    {
        var llm = new FakeGeradorLlm();
        await using var host = Host(new MemoryAnalysisLedger(), llm);
        using var anonimo = host.CreateClient();
        using var negado = await SendAsync(anonimo, AnalysisFixtures.Sample, "application/octet-stream");
        Assert.Equal(401, (int)negado.StatusCode);
        Assert.DoesNotContain("errorExplanation", await negado.Content.ReadAsStringAsync(Token), StringComparison.Ordinal);
        // 413 pelo Content-Length ocorre antes da autenticação: anônimo também não recebe explicação.
        using var anonimoGrande = await SendAsync(anonimo, new byte[30000], "application/octet-stream");
        Assert.Equal(413, (int)anonimoGrande.StatusCode);
        Assert.DoesNotContain("errorExplanation", await anonimoGrande.Content.ReadAsStringAsync(Token), StringComparison.Ordinal);

        using var semEscopo = host.CreateClient();
        Authenticate(semEscopo, host, "analysis.search");
        using var grande = await SendAsync(semEscopo, new byte[30000], "application/octet-stream");
        Assert.Equal(413, (int)grande.StatusCode);
        using var json = JsonDocument.Parse(await grande.Content.ReadAsStringAsync(Token));
        Assert.Equal("system", json.RootElement.GetProperty("errorExplanation").GetProperty("origin").GetString());
        Assert.Equal(0, llm.Calls);
    }

    /// <summary>JSON, multipart e corpo chunked acima do limite são recusados sem análise.</summary>
    [Theory, Trait("Category", "Integration")]
    [InlineData("application/json", 415)]
    [InlineData("multipart/form-data", 415)]
    [InlineData("chunked", 413)]
    public async Task ContratoDeMidiaEhAplicado(string scenario, int status)
    {
        var ledger = new MemoryAnalysisLedger();
        await using var host = Host(ledger, new FakeGeradorLlm());
        using var client = host.CreateClient();
        Authenticate(client, host, "analysis.execute");
        using HttpContent content = scenario == "chunked" ? new ChunkedContent() : new ByteArrayContent(AnalysisFixtures.Sample);
        content.Headers.ContentType = MediaTypeHeaderValue.Parse(scenario == "chunked" ? "application/octet-stream" : scenario);
        using var response = await client.PostAsync(Path, content, Token);
        Assert.Equal(status, (int)response.StatusCode);
        // Nenhuma análise: o único consumo é a explicação do erro, auditada na execução aberta para ela.
        Assert.All(ledger.Attempts.Values, attempt => Assert.Equal(LlmPrompts.ErroVersion, attempt.PromptVersion));
        Assert.Equal("failed", Assert.Single(ledger.Executions.Values).State);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Token));
        Assert.Equal("llm", json.RootElement.GetProperty("errorExplanation").GetProperty("origin").GetString());
    }

    private static AgentTestHost Host(MemoryAnalysisLedger ledger, FakeGeradorLlm llm)
    {
        var host = new AgentTestHost(new Uri("http://127.0.0.1:1/mcp"), services =>
        {
            services.RemoveAll<IGeradorLlm>(); services.AddSingleton<IGeradorLlm>(llm);
            services.RemoveAll<IAnalysisLedger>(); services.AddSingleton<IAnalysisLedger>(ledger);
            services.Configure<LayoutPolicyOptions>(options => options.Profiles = AnalysisFixtures.Layouts.Profiles);
        });
        host.UseKestrel(0);
        return host;
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, byte[] body, string contentType = "text/plain; charset=iso-8859-1", string query = "")
    {
        using var content = new ByteArrayContent(body);
        content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        return await client.PostAsync(Path + query, content, Token);
    }

    private static void Authenticate(HttpClient client, AgentTestHost host, string scope)
    {
        var jwt = new JwtSecurityToken("https://identity.synthetic.invalid", "api-agente-synthetic",
            [new Claim("sub", "synthetic-user"), new Claim("scope", scope), new Claim("organization_id", "synthetic-org")],
            DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(5), new SigningCredentials(host.Key, SecurityAlgorithms.HmacSha256));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(jwt));
    }

    private sealed class ChunkedContent : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            stream.WriteAsync(new byte[30000], CancellationToken.None).AsTask();

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}
