using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using A2A;
using Api.Agente.A2a.Contracts;
using Api.Agente.Analise;
using Api.Agente.Validacao;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;

namespace Api.Agente.Tests.Fixtures;

/// <summary>Host da Api.Agente com o servidor A2A da SOFIA ligado, tokens sintéticos e solicitações de exemplo.</summary>
internal static class SofiaFixtures
{
    public const string AgentId = "agente-sped-contribuicoes";
    public const string Permissao = "sofia.a2a";

    /// <summary>Texto do arquivo SPED sintético exatamente como a SOFIA o extrairia (Latin-1 decodificado, CRLF).</summary>
    public static string TextoSped => Encoding.Latin1.GetString(AnalysisFixtures.Sample);

    public static Dictionary<string, string?> Settings(bool enabled = true) => new()
    {
        ["Sofia:Enabled"] = enabled ? "true" : "false",
        ["Sofia:AgentId"] = AgentId,
        ["Sofia:AgentName"] = "Agente SPED Contribuições",
        ["Sofia:PublicUrl"] = "http://127.0.0.1/a2a",
        ["Sofia:MaxDocumentos"] = "5",
        ["Sofia:MaxCaracteresPorDocumento"] = "20000",
        ["Sofia:MaxCaracteresTotal"] = "40000",
        ["Sofia:MaxCaracteresPergunta"] = "2000",
        ["Sofia:MaxTarefasEmMemoria"] = "50",
        ["Limits:MaxRequestBytes"] = "200000"
    };

    public static AgentTestHost Host(MemoryAnalysisLedger ledger, IReadOnlyDictionary<string, string?>? settings = null, int porta = 0)
    {
        var host = new AgentTestHost(new Uri("http://127.0.0.1:1/mcp"), services =>
        {
            services.RemoveAll<IGeradorLlm>(); services.AddSingleton<IGeradorLlm>(new FakeGeradorLlm());
            services.RemoveAll<IAnalysisLedger>(); services.AddSingleton<IAnalysisLedger>(ledger);
            services.Configure<LayoutPolicyOptions>(options => options.Profiles = AnalysisFixtures.Layouts.Profiles);
        }, settings: settings ?? Settings());
        host.UseKestrel(porta);
        return host;
    }

    /// <summary>Agente publicado numa porta conhecida, para o card anunciar a URL real (descoberta em outro processo).</summary>
    public static (AgentTestHost Host, string Base, string Endpoint) Publicado(MemoryAnalysisLedger ledger, string idAgente)
    {
        var porta = PortaLivre();
        var baseUrl = $"http://127.0.0.1:{porta}";
        var settings = Settings();
        settings["Sofia:AgentId"] = idAgente;
        settings["Sofia:PublicUrl"] = baseUrl + "/a2a";
        var host = Host(ledger, settings, porta);
        return (host, baseUrl, baseUrl + "/a2a");
    }

    public static int PortaLivre()
    {
        using var ouvinte = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        ouvinte.Start();
        return ((System.Net.IPEndPoint)ouvinte.LocalEndpoint).Port;
    }

    public static string Token(AgentTestHost host, string scope = Permissao, string subject = "sofia-service", string organization = "infis") =>
        new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken("https://identity.synthetic.invalid", "api-agente-synthetic",
            [new Claim("sub", subject), new Claim("scope", scope), new Claim("organization_id", organization)],
            DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(5), new SigningCredentials(host.Key, SecurityAlgorithms.HmacSha256)));

    public static SolicitacaoAnaliseSofia Solicitacao(params DocumentoSofia[] documentos) =>
        new(SofiaContrato.Versao, Guid.NewGuid(), Guid.NewGuid(), new("Usuário Sintético"), "Verifique a estrutura dos arquivos.",
            documentos.Length == 0 ? [new("doc-1", "efd-2024-01.txt", TextoSped, "text/plain")] : documentos);

    public static string Json(SolicitacaoAnaliseSofia solicitacao) => System.Text.Json.JsonSerializer.Serialize(solicitacao, SofiaContrato.JsonOptions);

    public static MessageSendParams Mensagem(string texto) => new()
    {
        Message = new AgentMessage
        {
            Role = MessageRole.User,
            MessageId = Guid.NewGuid().ToString("D"),
            Parts = [new TextPart { Text = texto }]
        }
    };
}
