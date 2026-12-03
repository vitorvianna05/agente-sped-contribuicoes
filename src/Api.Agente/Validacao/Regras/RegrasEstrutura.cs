using System.Globalization;
using Api.Agente.Domain;
using Api.Agente.Domain.Validacao;

namespace Api.Agente.Validacao.Regras;

/// <summary>Converte ocorrências do leitor estrutural (SpedParser) em ocorrências de uma regra do catálogo.</summary>
internal abstract class RegraDoLeitor(string codigo, string fonte, Dictionary<string, string> mensagens, params string[] dependencias)
    : RegraBase(codigo, Severidade.Erro, Categoria.Estrutural, fonte, dependencias)
{
    public override ResultadoRegra Executar(ContextoValidacao contexto) => Resultado(contexto.Documento.Issues
        .Where(issue => mensagens.ContainsKey(issue.Code))
        .Select(issue => Nova(mensagens[issue.Code], linha: issue.LineNumber, encontrado: issue.Code)));
}

internal sealed class ArqCaracteres() : RegraDoLeitor("EFD.ARQ.001", Fontes.Arquivo, new()
{
    ["CONTROL_CHARACTER_NOT_ALLOWED"] = "Linha contém caractere de controle não permitido (fora de CR/LF)."
});

internal sealed class ArqFimDeLinha() : RegraDoLeitor("EFD.ARQ.002", Fontes.Arquivo, new()
{
    ["CRLF_REQUIRED"] = "Linha não termina com CRLF.",
    ["EMPTY_LINE"] = "Linha vazia não é permitida."
});

internal sealed class ArqDelimitadores() : RegraDoLeitor("EFD.ARQ.003", Fontes.Arquivo, new()
{
    ["INVALID_RECORD_DELIMITERS"] = "Linha deve iniciar e terminar com o caractere '|'.",
    ["INVALID_RECORD_CODE"] = "Código do registro (REG) deve ter 4 caracteres alfanuméricos maiúsculos."
});

internal sealed class ArqAberturaEncerramento() : RegraDoLeitor("EFD.ARQ.004", Fontes.Registro0000 + "; " + Fontes.Registro9999, new()
{
    ["OPENING_RECORD_MISSING"] = "Primeira linha deve ser o registro 0000.",
    ["OPENING_RECORD_NOT_FIRST"] = "Registro 0000 fora da primeira linha.",
    ["OPENING_RECORD_DUPLICATED"] = "Registro 0000 duplicado.",
    ["CLOSING_RECORD_MISSING"] = "Última linha deve ser o registro 9999.",
    ["CLOSING_RECORD_NOT_LAST"] = "Registro 9999 fora da última linha."
}, "EFD.ARQ.001", "EFD.ARQ.002", "EFD.ARQ.003");

internal sealed class TotLinhasArquivo() : RegraDoLeitor("EFD.TOT.004", Fontes.Registro9999, new()
{
    ["DECLARED_LINE_COUNT_INVALID"] = "QTD_LIN do registro 9999 não é um número inteiro.",
    ["DECLARED_LINE_COUNT_MISMATCH"] = "QTD_LIN do registro 9999 difere do total de linhas do arquivo."
}, "EFD.ARQ.004");

/// <summary>COD_VER e período identificam um único perfil de leiaute configurado (2020–2026); sem perfil a análise é unsupported.</summary>
internal sealed class Abertura0000Perfil() : RegraBase("EFD.0000.001", Severidade.Erro, Categoria.Estrutural, Fontes.Registro0000, "EFD.ARQ.004")
{
    /// <summary>Valor "esperado" da ocorrência de leiaute sem perfil (análise unsupported); demais ocorrências são erro do arquivo.</summary>
    public const string SemPerfil = "perfil configurado";

    public override ResultadoRegra Executar(ContextoValidacao contexto)
    {
        var abertura = contexto.Documento.Records[0];
        if (contexto.Documento.Issues.Any(issue => issue.Code == "DECLARED_LAYOUT_CODE_INVALID"))
        {
            return Resultado([Nova("COD_VER deve ter 3 dígitos.", abertura, "COD_VER", "3 dígitos", abertura.Fields.FirstOrDefault())]);
        }
        if (!Data(abertura, 6, out var inicio) || !Data(abertura, 7, out var fim) || inicio > fim)
        {
            return Resultado([Nova("Período (DT_INI/DT_FIN) inválido; não é possível identificar o perfil de leiaute.", abertura, "DT_INI")]);
        }
        contexto.Inicio = inicio;
        contexto.Fim = fim;
        var perfis = contexto.Perfis.Where(perfil => perfil.IsDefined && perfil.Code == contexto.Documento.DeclaredLayoutCode &&
            inicio >= perfil.From && fim <= perfil.Through).ToArray();
        if (inicio.Year < 2020 || fim.Year > 2026 || perfis.Length != 1)
        {
            return Resultado([Nova("COD_VER e período sem perfil de leiaute único configurado (escopo 2020–2026).", abertura, "COD_VER",
                SemPerfil, contexto.Documento.DeclaredLayoutCode)]);
        }
        contexto.PerfilAplicavel = perfis[0];
        return ResultadoRegra.Sem;
    }

    private static bool Data(SpedRecord registro, int posicao, out DateOnly data)
    {
        data = default;
        return registro.Fields.Length >= posicao - 1 &&
            DateOnly.TryParseExact(registro.GetField(posicao), "ddMMyyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out data);
    }
}

/// <summary>DT_INI no dia 1 e DT_FIN no último dia do mesmo mês; em situação especial (IND_SIT_ESP) só o mesmo mês.</summary>
internal sealed class Abertura0000Periodo() : RegraBase("EFD.0000.002", Severidade.Erro, Categoria.Estrutural, Fontes.Registro0000, "EFD.0000.001")
{
    public override ResultadoRegra Executar(ContextoValidacao contexto)
    {
        var abertura = contexto.Documento.Records[0];
        if (contexto.Inicio is not { } inicio || contexto.Fim is not { } fim) { return ResultadoRegra.Sem; }
        var especial = !string.IsNullOrEmpty(contexto.Campo(abertura, "IND_SIT_ESP"));
        var ocorrencias = new List<Ocorrencia>();
        if (inicio.Year != fim.Year || inicio.Month != fim.Month)
        { ocorrencias.Add(Nova("DT_INI e DT_FIN devem estar no mesmo mês.", abertura, "DT_FIN", "mesmo mês de DT_INI", abertura.GetField(7))); }
        else if (!especial && inicio.Day != 1)
        { ocorrencias.Add(Nova("DT_INI deve ser o primeiro dia do mês.", abertura, "DT_INI", "01" + inicio.ToString("MMyyyy", CultureInfo.InvariantCulture), abertura.GetField(6))); }
        else if (!especial && fim.Day != DateTime.DaysInMonth(fim.Year, fim.Month))
        { ocorrencias.Add(Nova("DT_FIN deve ser o último dia do mês.", abertura, "DT_FIN", DateTime.DaysInMonth(fim.Year, fim.Month) + fim.ToString("MMyyyy", CultureInfo.InvariantCulture), abertura.GetField(7))); }
        return Resultado(ocorrencias);
    }
}

internal sealed class Abertura0000Cnpj() : RegraBase("EFD.0000.003", Severidade.Erro, Categoria.Cadastral, Fontes.Registro0000, "EFD.0000.001")
{
    public override ResultadoRegra Executar(ContextoValidacao contexto)
    {
        var abertura = contexto.Documento.Records[0];
        var cnpj = contexto.Campo(abertura, "CNPJ");
        return DigitoVerificador.Cnpj(cnpj) ? ResultadoRegra.Sem
            : Resultado([Nova("CNPJ do registro 0000 inválido (dígito verificador ou formato).", abertura, "CNPJ", "CNPJ válido", cnpj)]);
    }
}

/// <summary>REG pertence a um bloco do leiaute; registros fora do esquema efd-006-v1 ficam com verificação de campos não realizada.</summary>
internal sealed class ArqRegistroDoLeiaute() : RegraBase("EFD.ARQ.005", Severidade.Erro, Categoria.Estrutural, Fontes.Esquema, "EFD.ARQ.004", "EFD.0000.001")
{
    public override ResultadoRegra Executar(ContextoValidacao contexto)
    {
        var ocorrencias = contexto.Documento.Records.Where(registro => contexto.Esquema.OrdemDoBloco(registro.Code) < 0)
            .Select(registro => Nova("Registro de bloco inexistente no leiaute.", registro, "REG", "bloco 0, A, C, D, F, I, M, P, 1 ou 9", registro.Code));
        var semEsquema = contexto.Documento.Records.Where(registro => contexto.Esquema.OrdemDoBloco(registro.Code) >= 0 && !contexto.TemEsquema(registro))
            .Select(registro => registro.Code).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        return Resultado(ocorrencias, semEsquema.Length == 0 ? null : new(Definicao.Codigo, MotivoNaoRealizada.EsquemaIndisponivel, semEsquema));
    }
}

/// <summary>Blocos presentes e na ordem 0, A, C, D, F, I, M, P, 1, 9.</summary>
internal sealed class BlcOrdem() : RegraBase("EFD.BLC.001", Severidade.Erro, Categoria.Estrutural, Fontes.Registro("0001/X001"), "EFD.ARQ.005")
{
    public override ResultadoRegra Executar(ContextoValidacao contexto)
    {
        var ocorrencias = new List<Ocorrencia>();
        var maior = -1;
        foreach (var registro in contexto.Documento.Records.Where(registro => registro.Code is not ("0000" or "9999")))
        {
            var ordem = contexto.Esquema.OrdemDoBloco(registro.Code);
            if (ordem < maior) { ocorrencias.Add(Nova("Registro fora da ordem dos blocos.", registro, "REG", "bloco " + contexto.Esquema.Blocos[maior] + " ou posterior", registro.Code)); }
            maior = Math.Max(maior, ordem);
        }
        foreach (var bloco in contexto.Esquema.Blocos.Where(bloco => !contexto.Registros(bloco + "001").Any()))
        { ocorrencias.Add(Nova($"Bloco {bloco} ausente (registro {bloco}001 não encontrado).", campo: "REG", esperado: bloco + "001")); }
        return Resultado(ocorrencias);
    }
}

/// <summary>Cada bloco tem uma abertura X001 (primeira do bloco) e um encerramento (X990 ou 9990, último do bloco).</summary>
internal sealed class BlcAberturaEncerramento() : RegraBase("EFD.BLC.002", Severidade.Erro, Categoria.Estrutural, Fontes.Registro("X001/X990"), "EFD.BLC.001")
{
    public override ResultadoRegra Executar(ContextoValidacao contexto)
    {
        var ocorrencias = new List<Ocorrencia>();
        foreach (var bloco in contexto.Esquema.Blocos)
        {
            var registros = Bloco(contexto, bloco);
            var abertura = bloco + "001";
            var encerramento = bloco == "9" ? "9990" : bloco + "990";
            if (registros.Count(registro => registro.Code == abertura) != 1 || registros.Count(registro => registro.Code == encerramento) != 1)
            { ocorrencias.Add(Nova($"Bloco {bloco} deve ter exatamente um {abertura} e um {encerramento}.", registros.FirstOrDefault(), "REG", abertura + "/" + encerramento)); continue; }
            if (registros[0].Code != abertura) { ocorrencias.Add(Nova($"{abertura} deve abrir o bloco {bloco}.", registros[0], "REG", abertura, registros[0].Code)); }
            if (registros[^1].Code != encerramento) { ocorrencias.Add(Nova($"{encerramento} deve encerrar o bloco {bloco}.", registros[^1], "REG", encerramento, registros[^1].Code)); }
        }
        return Resultado(ocorrencias);
    }

    internal static List<SpedRecord> Bloco(ContextoValidacao contexto, string bloco) => contexto.Documento.Records
        .Where(registro => registro.Code[..1] == bloco && registro.Code is not ("0000" or "9999")).ToList();
}

/// <summary>IND_MOV 0 exige registros além da abertura/encerramento; 1 os proíbe.</summary>
internal sealed class BlcIndicadorMovimento() : RegraBase("EFD.BLC.003", Severidade.Erro, Categoria.Estrutural, Fontes.Registro("X001"), "EFD.BLC.002")
{
    public override ResultadoRegra Executar(ContextoValidacao contexto) => Resultado(contexto.Esquema.Blocos.SelectMany(bloco =>
    {
        var registros = BlcAberturaEncerramento.Bloco(contexto, bloco);
        var abertura = registros[0];
        var comDados = registros.Count > 2;
        var indicador = contexto.Campo(abertura, "IND_MOV");
        return indicador == "0" && !comDados
            ? [Nova($"IND_MOV=0 no {abertura.Code}, mas o bloco não tem registros de dados.", abertura, "IND_MOV", "1", indicador)]
            : indicador == "1" && comDados
                ? new[] { Nova($"IND_MOV=1 no {abertura.Code}, mas o bloco tem registros de dados.", abertura, "IND_MOV", "0", indicador) }
                : [];
    }));
}

/// <summary>QTD_LIN do X990 = linhas do bloco, inclusive abertura e encerramento (e o 0000 no bloco 0).</summary>
internal sealed class BlcQuantidadeLinhas() : RegraBase("EFD.BLC.004", Severidade.Erro, Categoria.Estrutural, Fontes.Registro("X990"), "EFD.BLC.002")
{
    public override ResultadoRegra Executar(ContextoValidacao contexto) => Resultado(contexto.Esquema.Blocos.Where(bloco => bloco != "9").SelectMany(bloco =>
    {
        var registros = BlcAberturaEncerramento.Bloco(contexto, bloco);
        var encerramento = registros[^1];
        // O bloco 0 inclui o registro 0000 na contagem do 0990.
        var linhas = (registros.Count + (bloco == "0" ? 1 : 0)).ToString(CultureInfo.InvariantCulture);
        var informado = contexto.Campo(encerramento, "QTD_LIN_" + bloco);
        return informado == linhas ? []
            : new[] { Nova($"QTD_LIN_{bloco} difere das linhas do bloco {bloco}.", encerramento, "QTD_LIN_" + bloco, linhas, informado) };
    }));
}

/// <summary>Registro filho aparece sob o pai do esquema (ex.: C170 sob C100, M105 sob M100).</summary>
internal sealed class BlcHierarquia() : RegraBase("EFD.BLC.005", Severidade.Erro, Categoria.Estrutural, Fontes.Esquema, "EFD.BLC.002")
{
    public override ResultadoRegra Executar(ContextoValidacao contexto) => Resultado(contexto.Documento.Records
        .Where(registro => contexto.Esquema.Registro(registro.Code)?.Pai is { } esperado && contexto.Pai(registro)?.Code != esperado)
        .Select(registro => Nova($"Registro {registro.Code} fora da hierarquia: deve estar sob {contexto.Esquema.Registro(registro.Code)!.Pai}.",
            registro, "REG", contexto.Esquema.Registro(registro.Code)!.Pai, contexto.Pai(registro)?.Code)));
}

/// <summary>Um 9900 por tipo de registro presente (inclusive 9900, 9990 e 9999), sem tipo ausente, extra ou duplicado.</summary>
internal sealed class TotTiposRegistro() : RegraBase("EFD.TOT.001", Severidade.Erro, Categoria.Estrutural, Fontes.Registro("9900"), "EFD.ARQ.005")
{
    public override ResultadoRegra Executar(ContextoValidacao contexto)
    {
        var presentes = contexto.Documento.Records.Select(registro => registro.Code).ToHashSet(StringComparer.Ordinal);
        var declarados = contexto.Registros("9900").Select(registro => (Registro: registro, Tipo: contexto.Campo(registro, "REG_BLC") ?? "")).ToArray();
        var ocorrencias = new List<Ocorrencia>();
        foreach (var tipo in presentes.Where(tipo => declarados.All(item => item.Tipo != tipo)).Order(StringComparer.Ordinal))
        { ocorrencias.Add(Nova($"Registro {tipo} presente sem 9900 correspondente.", campo: "REG_BLC", esperado: tipo)); }
        foreach (var (registro, tipo) in declarados.Where(item => !presentes.Contains(item.Tipo)))
        { ocorrencias.Add(Nova($"9900 informa {tipo}, ausente no arquivo.", registro, "REG_BLC", encontrado: tipo)); }
        foreach (var grupo in declarados.GroupBy(item => item.Tipo).Where(grupo => grupo.Count() > 1))
        { ocorrencias.Add(Nova($"9900 duplicado para {grupo.Key}.", grupo.Last().Registro, "REG_BLC", encontrado: grupo.Key)); }
        return Resultado(ocorrencias);
    }
}

internal sealed class TotQuantidadePorTipo() : RegraBase("EFD.TOT.002", Severidade.Erro, Categoria.Estrutural, Fontes.Registro("9900"), "EFD.TOT.001")
{
    public override ResultadoRegra Executar(ContextoValidacao contexto) => Resultado(contexto.Registros("9900").SelectMany(registro =>
    {
        var tipo = contexto.Campo(registro, "REG_BLC") ?? "";
        var real = contexto.Registros(tipo).Count().ToString(CultureInfo.InvariantCulture);
        var informado = contexto.Campo(registro, "QTD_REG_BLC");
        return informado == real ? [] : new[] { Nova($"QTD_REG_BLC de {tipo} difere da quantidade de registros.", registro, "QTD_REG_BLC", real, informado) };
    }));
}

internal sealed class TotLinhasBloco9() : RegraBase("EFD.TOT.003", Severidade.Erro, Categoria.Estrutural, Fontes.Registro("9990"), "EFD.BLC.002")
{
    public override ResultadoRegra Executar(ContextoValidacao contexto)
    {
        var encerramento = contexto.Registros("9990").Single();
        // 9001..9990 mais o 9999, conforme o guia.
        var linhas = (BlcAberturaEncerramento.Bloco(contexto, "9").Count + 1).ToString(CultureInfo.InvariantCulture);
        var informado = contexto.Campo(encerramento, "QTD_LIN_9");
        return informado == linhas ? ResultadoRegra.Sem
            : Resultado([Nova("QTD_LIN_9 difere das linhas do bloco 9 (inclusive 9999).", encerramento, "QTD_LIN_9", linhas, informado)]);
    }
}

/// <summary>Quantidade de campos do registro igual à do esquema.</summary>
internal sealed class CmpQuantidade() : RegraBase("EFD.CMP.001", Severidade.Erro, Categoria.Estrutural, Fontes.Esquema, "EFD.ARQ.005")
{
    public override ResultadoRegra Executar(ContextoValidacao contexto) => Resultado(contexto.Documento.Records
        .Where(registro => contexto.Esquema.Registro(registro.Code) is { } esquema && esquema.Campos.Length != registro.Fields.Length + 1)
        .Select(registro => Nova($"Registro {registro.Code} com quantidade de campos diferente do leiaute.", registro, "REG",
            contexto.Esquema.Registro(registro.Code)!.Campos.Length.ToString(CultureInfo.InvariantCulture),
            (registro.Fields.Length + 1).ToString(CultureInfo.InvariantCulture))));
}

/// <summary>Base das verificações campo a campo (registros com esquema e contagem correta).</summary>
internal abstract class RegraDeCampo(string codigo) : RegraBase(codigo, Severidade.Erro, Categoria.Estrutural, Fontes.Esquema, "EFD.CMP.001")
{
    public override ResultadoRegra Executar(ContextoValidacao contexto)
    {
        var ocorrencias = new List<Ocorrencia>();
        foreach (var registro in contexto.Documento.Records)
        {
            if (contexto.Esquema.Registro(registro.Code) is not { } esquema) { continue; }
            for (var indice = 1; indice < esquema.Campos.Length; indice++)
            {
                var campo = esquema.Campos[indice];
                if (Verificar(campo, registro.Fields[indice - 1]) is { } problema)
                { ocorrencias.Add(Nova(problema.Mensagem, registro, campo.Nome, problema.Esperado, registro.Fields[indice - 1])); }
            }
        }
        return Resultado(ocorrencias);
    }

    protected abstract (string Mensagem, string Esperado)? Verificar(Leiaute.CampoEsquema campo, string valor);
}

internal sealed class CmpObrigatorio() : RegraDeCampo("EFD.CMP.002")
{
    protected override (string, string)? Verificar(Leiaute.CampoEsquema campo, string valor) =>
        campo.Obrigatorio && valor.Length == 0 ? ($"Campo obrigatório {campo.Nome} não preenchido.", "preenchido") : null;
}

internal sealed class CmpFormato() : RegraDeCampo("EFD.CMP.003")
{
    protected override (string, string)? Verificar(Leiaute.CampoEsquema campo, string valor)
    {
        if (valor.Length == 0) { return null; }
        if (campo.TamanhoFixo is { } tamanho && valor.Length != tamanho) { return ($"Campo {campo.Nome} com tamanho diferente de {tamanho}.", tamanho + " caracteres"); }
        return campo.Tipo switch
        {
            "D" when !DateOnly.TryParseExact(valor, "ddMMyyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) =>
                ($"Data inválida em {campo.Nome}.", "DDMMAAAA"),
            "N" when campo.Decimais == 0 && !valor.All(char.IsAsciiDigit) =>
                ($"Campo numérico {campo.Nome} deve conter só dígitos.", "dígitos"),
            "N" when campo.Decimais > 0 && !DecimaisValidos(valor, campo.Decimais) =>
                ($"Campo numérico {campo.Nome} com formato inválido.", $"número com vírgula e até {campo.Decimais} casas"),
            _ => null
        };
    }

    private static bool DecimaisValidos(string valor, int decimais)
    {
        if (ContextoValidacao.Numero.Ler(valor) is null) { return false; }
        var virgula = valor.IndexOf(',', StringComparison.Ordinal);
        return virgula < 0 || valor.Length - virgula - 1 <= decimais;
    }
}

internal sealed class CmpDominio() : RegraDeCampo("EFD.CMP.004")
{
    protected override (string, string)? Verificar(Leiaute.CampoEsquema campo, string valor) =>
        valor.Length > 0 && campo.Dominio is { Length: > 0 } dominio && !dominio.Contains(valor, StringComparer.Ordinal)
            ? ($"Valor fora do domínio em {campo.Nome}.", string.Join(", ", dominio)) : null;
}
