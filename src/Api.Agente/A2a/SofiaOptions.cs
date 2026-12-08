using System.Text.RegularExpressions;
using Api.Agente.A2a.Contracts;
using Microsoft.Extensions.Options;

namespace Api.Agente.A2a;

/// <summary>Servidor A2A para a SOFIA (Feature 003). Desligado por padrão; tudo explícito quando ligado.</summary>
internal sealed class SofiaOptions
{
    public const string Section = "Sofia";
    public const string Rota = "/a2a";
    public const string Permissao = "sofia.a2a";

    public bool Enabled { get; set; }
    /// <summary>idAgente do contrato e do Agent Card; deve coincidir com o registry da SOFIA.</summary>
    public string? AgentId { get; set; }
    public string? AgentName { get; set; }
    /// <summary>URL pública do endpoint JSON-RPC anunciada no Agent Card (termina em /a2a).</summary>
    public string? PublicUrl { get; set; }
    /// <summary>Resumo por LLM em cada documento; desligado por padrão (custo pactuado antes).</summary>
    public bool GerarResumo { get; set; }
    public int MaxDocumentos { get; set; }
    public int MaxCaracteresPorDocumento { get; set; }
    public int MaxCaracteresTotal { get; set; }
    public int MaxCaracteresPergunta { get; set; }
    /// <summary>Tarefas e chaves de idempotência mantidas em memória (sem persistência até política aprovada).</summary>
    public int MaxTarefasEmMemoria { get; set; }

    public LimitesSofia Limites(long maxRequestBytes) => new((int)Math.Min(int.MaxValue, maxRequestBytes),
        MaxDocumentos, MaxCaracteresPorDocumento, MaxCaracteresTotal, MaxCaracteresPergunta);
}

internal sealed partial class SofiaOptionsValidator(IHostEnvironment environment) : IValidateOptions<SofiaOptions>
{
    public ValidateOptionsResult Validate(string? name, SofiaOptions options)
    {
        if (!options.Enabled) { return ValidateOptionsResult.Success; }
        var local = environment.IsDevelopment() || environment.IsEnvironment("Testing");
        if (options.AgentId is null || !IdAgente().IsMatch(options.AgentId) || string.IsNullOrWhiteSpace(options.AgentName) ||
            options.AgentName.Length > SofiaContrato.MaxCaracteresIdentificador)
        {
            return ValidateOptionsResult.Fail("Sofia:AgentId (minúsculas, dígitos e hífen, até 64) e Sofia:AgentName são obrigatórios.");
        }

        if (!Uri.TryCreate(options.PublicUrl, UriKind.Absolute, out var url) || url.UserInfo.Length != 0 || url.Query.Length != 0 ||
            url.Fragment.Length != 0 || url.AbsolutePath.TrimEnd('/') != SofiaOptions.Rota ||
            !(url.Scheme == Uri.UriSchemeHttps || local && url.Scheme == Uri.UriSchemeHttp))
        {
            return ValidateOptionsResult.Fail("Sofia:PublicUrl deve ser absoluta, terminar em /a2a e usar HTTPS fora de Development/Testing.");
        }

        if (options.MaxDocumentos <= 0 || options.MaxCaracteresPorDocumento <= 0 || options.MaxCaracteresTotal < options.MaxCaracteresPorDocumento ||
            options.MaxCaracteresPergunta <= 0 || options.MaxTarefasEmMemoria <= 0)
        {
            return ValidateOptionsResult.Fail("Sofia exige limites explícitos de documentos, caracteres, pergunta e tarefas em memória.");
        }

        return ValidateOptionsResult.Success;
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex IdAgente();
}
