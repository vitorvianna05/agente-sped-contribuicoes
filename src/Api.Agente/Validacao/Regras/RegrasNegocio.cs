using Api.Agente.Domain;
using Api.Agente.Domain.Validacao;

namespace Api.Agente.Validacao.Regras;

/// <summary>Comparações monetárias com tolerância explícita (0,01) e mensagens padronizadas.</summary>
internal abstract class RegraDeValores(string codigo, string severidade, string categoria, string fonte, params string[] dependencias)
    : RegraBase(codigo, severidade, categoria, fonte, dependencias)
{
    protected const decimal Tolerancia = 0.01m;

    protected Ocorrencia? Comparar(SpedRecord registro, string campo, decimal? informado, decimal esperado, string descricao) =>
        informado is { } valor && Math.Abs(valor - esperado) <= Tolerancia ? null
            : Nova($"{campo} {(informado is null ? "ausente" : "diverge")}: {descricao}.", registro, campo,
                ContextoValidacao.Numero.Formatar(esperado), informado is { } atual ? ContextoValidacao.Numero.Formatar(atual) : null);

    protected static decimal Valor(ContextoValidacao contexto, SpedRecord registro, string campo) => contexto.Valor(registro, campo) ?? 0m;
}

/// <summary>Códigos de contribuição (COD_CONT, tabela 4.3.5) classificados por regime; demais ficam sem classificação.</summary>
internal static class CodigosContribuicao
{
    public static readonly string[] NaoCumulativos = ["01", "02", "03", "04", "71"];
    public static readonly string[] Cumulativos = ["51", "52", "53", "54", "72"];
    public static bool Classificado(string? codigo) => NaoCumulativos.Contains(codigo) || Cumulativos.Contains(codigo);
}

// ---------- Cadastros ----------

internal sealed class CadDocumentosParticipantes() : RegraBase("EFD.CAD.001", Severidade.Erro, Categoria.Cadastral, Fontes.Registro("0140/0150"), "EFD.CMP.003")
{
    public override ResultadoRegra Executar(ContextoValidacao contexto)
    {
        var ocorrencias = new List<Ocorrencia>();
        foreach (var registro in contexto.Registros("0140").Concat(contexto.Registros("0150")))
        {
            var cnpj = contexto.Campo(registro, "CNPJ");
            if (!string.IsNullOrEmpty(cnpj) && !DigitoVerificador.Cnpj(cnpj)) { ocorrencias.Add(Nova($"CNPJ inválido no registro {registro.Code}.", registro, "CNPJ", "CNPJ válido", cnpj)); }
            if (registro.Code == "0150" && contexto.Campo(registro, "CPF") is { Length: > 0 } cpf && !DigitoVerificador.Cpf(cpf))
            { ocorrencias.Add(Nova("CPF inválido no registro 0150.", registro, "CPF", "CPF válido", cpf)); }
        }
        return Resultado(ocorrencias);
    }
}

internal sealed class CadParticipanteReferenciado() : RegraBase("EFD.CAD.002", Severidade.Erro, Categoria.Cadastral, Fontes.Registro("0150"), "EFD.CMP.002")
{
    public override ResultadoRegra Executar(ContextoValidacao contexto)
    {
        var participantes = contexto.Registros("0150").Select(registro => contexto.Campo(registro, "COD_PART")).ToHashSet(StringComparer.Ordinal);
        return Resultado(contexto.Registros("C100")
            .Where(registro => contexto.Campo(registro, "COD_PART") is { Length: > 0 } codigo && !participantes.Contains(codigo))
            .Select(registro => Nova("COD_PART do C100 não cadastrado no 0150.", registro, "COD_PART", "código do 0150", contexto.Campo(registro, "COD_PART"))));
    }
}

internal sealed class CadItemUnidade() : RegraBase("EFD.CAD.003", Severidade.Erro, Categoria.Cadastral, Fontes.Registro("0190/0200"), "EFD.CMP.002")
{
    public override ResultadoRegra Executar(ContextoValidacao contexto)
    {
        var itens = contexto.Registros("0200").Select(registro => contexto.Campo(registro, "COD_ITEM")).ToHashSet(StringComparer.Ordinal);
        var unidades = contexto.Registros("0190").Select(registro => contexto.Campo(registro, "UNID")).ToHashSet(StringComparer.Ordinal);
        var ocorrencias = new List<Ocorrencia>();
        foreach (var registro in contexto.Registros("C170"))
        {
            if (contexto.Campo(registro, "COD_ITEM") is { Length: > 0 } item && !itens.Contains(item)) { ocorrencias.Add(Nova("COD_ITEM do C170 não cadastrado no 0200.", registro, "COD_ITEM", "código do 0200", item)); }
            if (contexto.Campo(registro, "UNID") is { Length: > 0 } unidade && !unidades.Contains(unidade)) { ocorrencias.Add(Nova("UNID do C170 não cadastrada no 0190.", registro, "UNID", "unidade do 0190", unidade)); }
        }
        foreach (var registro in contexto.Registros("0200"))
        {
            if (contexto.Campo(registro, "UNID_INV") is { Length: > 0 } unidade && !unidades.Contains(unidade)) { ocorrencias.Add(Nova("UNID_INV do 0200 não cadastrada no 0190.", registro, "UNID_INV", "unidade do 0190", unidade)); }
        }
        return Resultado(ocorrencias);
    }
}

internal sealed class CadContaContabil() : RegraBase("EFD.CAD.004", Severidade.Alerta, Categoria.Cadastral, Fontes.Registro("0500"), "EFD.CMP.002")
{
    public override ResultadoRegra Executar(ContextoValidacao contexto)
    {
        var contas = contexto.Registros("0500").Select(registro => contexto.Campo(registro, "COD_CTA")).ToHashSet(StringComparer.Ordinal);
        return Resultado(contexto.Registros("C170")
            .Where(registro => contexto.Campo(registro, "COD_CTA") is { Length: > 0 } conta && !contas.Contains(conta))
            .Select(registro => Nova("COD_CTA do C170 não cadastrada no 0500.", registro, "COD_CTA", "conta do 0500", contexto.Campo(registro, "COD_CTA"))));
    }
}

internal sealed class CadEstabelecimentoEscrituracao() : RegraBase("EFD.CAD.005", Severidade.Erro, Categoria.Cadastral, Fontes.Registro("C010"), "EFD.CAD.001")
{
    public override ResultadoRegra Executar(ContextoValidacao contexto)
    {
        var estabelecimentos = contexto.Registros("0140").Select(registro => contexto.Campo(registro, "CNPJ")).ToHashSet(StringComparer.Ordinal);
        return Resultado(contexto.Registros("C010")
            .Where(registro => !estabelecimentos.Contains(contexto.Campo(registro, "CNPJ")))
            .Select(registro => Nova("CNPJ do C010 não corresponde a estabelecimento do 0140.", registro, "CNPJ", "CNPJ do 0140", contexto.Campo(registro, "CNPJ"))));
    }
}

// ---------- Documentos (bloco C) ----------

/// <summary>Por item: VL_PIS/VL_COFINS = base × alíquota / 100 quando a base é em valor.</summary>
internal sealed class DocCalculoItem() : RegraDeValores("EFD.DOC.001", Severidade.Erro, Categoria.Calculo, Fontes.Registro("C170"), "EFD.CMP.003")
{
    public override ResultadoRegra Executar(ContextoValidacao contexto)
    {
        var ocorrencias = new List<Ocorrencia?>();
        foreach (var item in contexto.Registros("C170"))
        {
            foreach (var tributo in new[] { "PIS", "COFINS" })
            {
                if (contexto.Valor(item, "VL_BC_" + tributo) is { } base_ && contexto.Valor(item, "ALIQ_" + tributo) is { } aliquota)
                {
                    ocorrencias.Add(Comparar(item, "VL_" + tributo, contexto.Valor(item, "VL_" + tributo), Math.Round(base_ * aliquota / 100m, 2),
                        $"esperado VL_BC_{tributo} × ALIQ_{tributo} / 100"));
                }
            }
        }
        return Resultado(ocorrencias.OfType<Ocorrencia>());
    }
}

/// <summary>C100 VL_PIS/VL_COFINS = soma dos C170 do documento.</summary>
internal sealed class DocTotalDocumento() : RegraDeValores("EFD.DOC.002", Severidade.Erro, Categoria.Calculo, Fontes.Registro("C100/C170"), "EFD.DOC.001")
{
    public override ResultadoRegra Executar(ContextoValidacao contexto)
    {
        var ocorrencias = new List<Ocorrencia?>();
        foreach (var documento in contexto.Registros("C100"))
        {
            var itens = contexto.Filhos(documento, "C170").ToArray();
            if (itens.Length == 0) { continue; }
            foreach (var tributo in new[] { "PIS", "COFINS" })
            {
                ocorrencias.Add(Comparar(documento, "VL_" + tributo, contexto.Valor(documento, "VL_" + tributo),
                    itens.Sum(item => Valor(contexto, item, "VL_" + tributo)), $"esperado soma dos C170 do documento"));
            }
        }
        return Resultado(ocorrencias.OfType<Ocorrencia>());
    }
}

/// <summary>CST de débito (01/02) com alíquota coerente com a alíquota básica do 0110 (não cumulativo).</summary>
internal sealed class DocAliquotaRegime() : RegraBase("EFD.DOC.003", Severidade.Alerta, Categoria.Calculo, Fontes.Registro("0110/C170"), "EFD.CMP.004")
{
    public override ResultadoRegra Executar(ContextoValidacao contexto)
    {
        var regime = contexto.Registros("0110").FirstOrDefault();
        if (regime is null || contexto.Campo(regime, "COD_INC_TRIB") != "1" || contexto.Campo(regime, "COD_TIPO_CONT") != "1") { return ResultadoRegra.Sem; }
        var ocorrencias = new List<Ocorrencia>();
        foreach (var item in contexto.Registros("C170"))
        {
            foreach (var (tributo, basica) in new[] { ("PIS", 1.65m), ("COFINS", 7.6m) })
            {
                if (contexto.Campo(item, "CST_" + tributo) == "01" && contexto.Valor(item, "ALIQ_" + tributo) is { } aliquota && aliquota != basica)
                {
                    ocorrencias.Add(Nova($"CST 01 com ALIQ_{tributo} diferente da alíquota básica do regime não cumulativo.", item, "ALIQ_" + tributo,
                        ContextoValidacao.Numero.Formatar(basica), contexto.Campo(item, "ALIQ_" + tributo)));
                }
            }
        }
        return Resultado(ocorrencias);
    }
}

/// <summary>CHV_NFE: 44 dígitos, DV válido e CNPJ/modelo/série/número coerentes com o C100.</summary>
internal sealed class DocChaveNfe() : RegraBase("EFD.DOC.004", Severidade.Alerta, Categoria.Cadastral, Fontes.Registro("C100"), "EFD.CMP.003")
{
    public override ResultadoRegra Executar(ContextoValidacao contexto)
    {
        var empresa = contexto.Campo(contexto.Documento.Records[0], "CNPJ");
        // 0150 é filho do 0140: o mesmo COD_PART se repete entre estabelecimentos (e pode repetir no mesmo).
        // Chave (CNPJ do 0140, COD_PART); o primeiro cadastro vale. Sem estabelecimento, só um CNPJ inequívoco no arquivo.
        var porEstabelecimento = new Dictionary<(string Estabelecimento, string Participante), string?>();
        foreach (var participante in contexto.Registros("0150"))
        {
            var estabelecimento = contexto.Pai(participante) is { Code: "0140" } pai ? contexto.Campo(pai, "CNPJ") ?? "" : "";
            porEstabelecimento.TryAdd((estabelecimento, contexto.Campo(participante, "COD_PART") ?? ""), contexto.Campo(participante, "CNPJ"));
        }
        var inequivocos = contexto.Registros("0150")
            .GroupBy(registro => contexto.Campo(registro, "COD_PART") ?? "", StringComparer.Ordinal)
            .Select(grupo => (Codigo: grupo.Key, Cnpjs: grupo.Select(registro => contexto.Campo(registro, "CNPJ")).Where(cnpj => !string.IsNullOrEmpty(cnpj)).Distinct(StringComparer.Ordinal).ToArray()))
            .Where(item => item.Cnpjs.Length == 1)
            .ToDictionary(item => item.Codigo, item => item.Cnpjs[0], StringComparer.Ordinal);
        var ocorrencias = new List<Ocorrencia>();
        foreach (var documento in contexto.Registros("C100"))
        {
            if (contexto.Campo(documento, "CHV_NFE") is not { Length: > 0 } chave) { continue; }
            if (!DigitoVerificador.ChaveNfe(chave)) { ocorrencias.Add(Nova("Chave da NF-e com dígito verificador inválido.", documento, "CHV_NFE", "chave válida", chave)); continue; }
            // C100 é filho do C010: emissão própria usa o CNPJ do estabelecimento (filial), não só o da matriz no 0000.
            var estabelecimento = contexto.Pai(documento) is { Code: "C010" } c010 ? contexto.Campo(c010, "CNPJ") : null;
            var codigoParticipante = contexto.Campo(documento, "COD_PART") ?? "";
            var emitente = contexto.Campo(documento, "IND_EMIT") == "0" ? estabelecimento is { Length: 14 } ? estabelecimento : empresa
                : porEstabelecimento.TryGetValue((estabelecimento ?? "", codigoParticipante), out var cnpj) ? cnpj
                : inequivocos.GetValueOrDefault(codigoParticipante);
            if (emitente is { Length: 14 } && chave[6..20] != emitente) { ocorrencias.Add(Nova("CNPJ da chave difere do emitente do documento.", documento, "CHV_NFE", emitente, chave[6..20])); }
            if (chave[20..22] != contexto.Campo(documento, "COD_MOD")) { ocorrencias.Add(Nova("Modelo na chave difere de COD_MOD.", documento, "CHV_NFE", contexto.Campo(documento, "COD_MOD"), chave[20..22])); }
            if (int.TryParse(contexto.Campo(documento, "NUM_DOC"), out var numero) && int.Parse(chave[25..34], System.Globalization.CultureInfo.InvariantCulture) != numero)
            { ocorrencias.Add(Nova("Número na chave difere de NUM_DOC.", documento, "CHV_NFE", contexto.Campo(documento, "NUM_DOC"), chave[25..34])); }
        }
        return Resultado(ocorrencias);
    }
}

// ---------- Apuração (bloco M) ----------

/// <summary>M100/M500: crédito = base × alíquota; disponível = crédito + acréscimos − reduções − diferido; saldo = disponível − descontado.</summary>
internal sealed class ApuCredito() : RegraDeValores("EFD.APU.001", Severidade.Erro, Categoria.Apuracao, Fontes.Registro("M100/M500"), "EFD.CMP.003")
{
    public override ResultadoRegra Executar(ContextoValidacao contexto)
    {
        var ocorrencias = new List<Ocorrencia?>();
        foreach (var (codigo, tributo, diferido) in new[] { ("M100", "PIS", "VL_CRED_DIF"), ("M500", "COFINS", "VL_CRED_DIFER") })
        {
            foreach (var credito in contexto.Registros(codigo))
            {
                if (contexto.Valor(credito, "VL_BC_" + tributo) is { } base_ && contexto.Valor(credito, "ALIQ_" + tributo) is { } aliquota)
                { ocorrencias.Add(Comparar(credito, "VL_CRED", contexto.Valor(credito, "VL_CRED"), Math.Round(base_ * aliquota / 100m, 2), $"esperado VL_BC_{tributo} × ALIQ_{tributo} / 100")); }
                var disponivel = Valor(contexto, credito, "VL_CRED") + Valor(contexto, credito, "VL_AJUS_ACRES") - Valor(contexto, credito, "VL_AJUS_REDUC") - Valor(contexto, credito, diferido);
                ocorrencias.Add(Comparar(credito, "VL_CRED_DISP", contexto.Valor(credito, "VL_CRED_DISP"), disponivel, $"esperado VL_CRED + VL_AJUS_ACRES − VL_AJUS_REDUC − {diferido}"));
                ocorrencias.Add(Comparar(credito, "SLD_CRED", contexto.Valor(credito, "SLD_CRED"), Valor(contexto, credito, "VL_CRED_DISP") - Valor(contexto, credito, "VL_CRED_DESC"), "esperado VL_CRED_DISP − VL_CRED_DESC"));
            }
        }
        return Resultado(ocorrencias.OfType<Ocorrencia>());
    }
}

internal sealed class ApuDetalhamentoCredito() : RegraDeValores("EFD.APU.002", Severidade.Erro, Categoria.Apuracao, Fontes.Registro("M105/M505"), "EFD.APU.001")
{
    public override ResultadoRegra Executar(ContextoValidacao contexto)
    {
        var ocorrencias = new List<Ocorrencia?>();
        foreach (var (codigo, filho, tributo) in new[] { ("M100", "M105", "PIS"), ("M500", "M505", "COFINS") })
        {
            foreach (var credito in contexto.Registros(codigo))
            {
                var detalhes = contexto.Filhos(credito, filho).ToArray();
                if (detalhes.Length == 0 || contexto.Valor(credito, "VL_BC_" + tributo) is null) { continue; }
                ocorrencias.Add(Comparar(credito, "VL_BC_" + tributo, contexto.Valor(credito, "VL_BC_" + tributo),
                    detalhes.Sum(detalhe => Valor(contexto, detalhe, "VL_BC_" + tributo)), $"esperado soma dos {filho}"));
            }
        }
        return Resultado(ocorrencias.OfType<Ocorrencia>());
    }
}

/// <summary>M210/M610: base ajustada, contribuição apurada e contribuição do período.</summary>
internal sealed class ApuContribuicao() : RegraDeValores("EFD.APU.003", Severidade.Erro, Categoria.Apuracao, Fontes.Registro("M210/M610"), "EFD.CMP.003")
{
    public override ResultadoRegra Executar(ContextoValidacao contexto)
    {
        var ocorrencias = new List<Ocorrencia?>();
        foreach (var (codigo, tributo) in new[] { ("M210", "PIS"), ("M610", "COFINS") })
        {
            foreach (var contribuicao in contexto.Registros(codigo))
            {
                var ajustada = Valor(contexto, contribuicao, "VL_BC_CONT") + Valor(contexto, contribuicao, "VL_AJUS_ACRES_BC_" + tributo) - Valor(contexto, contribuicao, "VL_AJUS_REDUC_BC_" + tributo);
                ocorrencias.Add(Comparar(contribuicao, "VL_BC_CONT_AJUS", contexto.Valor(contribuicao, "VL_BC_CONT_AJUS"), ajustada, "esperado VL_BC_CONT + ajustes de acréscimo − redução da base"));
                if (contexto.Valor(contribuicao, "ALIQ_" + tributo) is { } aliquota)
                { ocorrencias.Add(Comparar(contribuicao, "VL_CONT_APUR", contexto.Valor(contribuicao, "VL_CONT_APUR"), Math.Round(Valor(contexto, contribuicao, "VL_BC_CONT_AJUS") * aliquota / 100m, 2), $"esperado VL_BC_CONT_AJUS × ALIQ_{tributo} / 100")); }
                var periodo = Valor(contexto, contribuicao, "VL_CONT_APUR") + Valor(contexto, contribuicao, "VL_AJUS_ACRES") - Valor(contexto, contribuicao, "VL_AJUS_REDUC")
                    - Valor(contexto, contribuicao, "VL_CONT_DIFER") + Valor(contexto, contribuicao, "VL_CONT_DIFER_ANT");
                ocorrencias.Add(Comparar(contribuicao, "VL_CONT_PER", contexto.Valor(contribuicao, "VL_CONT_PER"), periodo, "esperado apurada + acréscimos − reduções − diferida + diferida anterior"));
            }
        }
        return Resultado(ocorrencias.OfType<Ocorrencia>());
    }
}

/// <summary>M200/M600: totais do período a partir dos M210/M610 e dos créditos descontados.</summary>
internal sealed class ApuConsolidacao() : RegraDeValores("EFD.APU.004", Severidade.Erro, Categoria.Apuracao, Fontes.Registro("M200/M600"), "EFD.APU.001", "EFD.APU.003")
{
    public override ResultadoRegra Executar(ContextoValidacao contexto)
    {
        var ocorrencias = new List<Ocorrencia?>();
        var naoClassificados = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var (codigo, contribuicoes, creditos) in new[] { ("M200", "M210", "M100"), ("M600", "M610", "M500") })
        {
            var consolidacao = contexto.Registros(codigo).FirstOrDefault();
            if (consolidacao is null) { continue; }
            var itens = contexto.Filhos(consolidacao, contribuicoes).ToArray();
            foreach (var item in itens.Where(item => !CodigosContribuicao.Classificado(contexto.Campo(item, "COD_CONT")))) { naoClassificados.Add(contribuicoes); }
            decimal Soma(string[] codigos) => itens.Where(item => codigos.Contains(contexto.Campo(item, "COD_CONT"))).Sum(item => Valor(contexto, item, "VL_CONT_PER"));
            ocorrencias.Add(Comparar(consolidacao, "VL_TOT_CONT_NC_PER", contexto.Valor(consolidacao, "VL_TOT_CONT_NC_PER"), Soma(CodigosContribuicao.NaoCumulativos), $"esperado soma dos {contribuicoes} não cumulativos"));
            ocorrencias.Add(Comparar(consolidacao, "VL_TOT_CONT_CUM_PER", contexto.Valor(consolidacao, "VL_TOT_CONT_CUM_PER"), Soma(CodigosContribuicao.Cumulativos), $"esperado soma dos {contribuicoes} cumulativos"));
            ocorrencias.Add(Comparar(consolidacao, "VL_TOT_CRED_DESC", contexto.Valor(consolidacao, "VL_TOT_CRED_DESC"),
                contexto.Registros(creditos).Sum(credito => Valor(contexto, credito, "VL_CRED_DESC")), $"esperado soma de VL_CRED_DESC dos {creditos}"));
        }
        return Resultado(ocorrencias.OfType<Ocorrencia>(), naoClassificados.Count == 0 ? null : new(Definicao.Codigo, "COD_CONT_NOT_CLASSIFIED", naoClassificados.ToArray()));
    }
}

/// <summary>M200/M600: devida, a recolher e total a recolher.</summary>
internal sealed class ApuValoresARecolher() : RegraDeValores("EFD.APU.005", Severidade.Erro, Categoria.Apuracao, Fontes.Registro("M200/M600"), "EFD.APU.004")
{
    public override ResultadoRegra Executar(ContextoValidacao contexto)
    {
        var ocorrencias = new List<Ocorrencia?>();
        foreach (var consolidacao in contexto.Registros("M200").Concat(contexto.Registros("M600")))
        {
            decimal V(string campo) => Valor(contexto, consolidacao, campo);
            ocorrencias.Add(Comparar(consolidacao, "VL_TOT_CONT_NC_DEV", contexto.Valor(consolidacao, "VL_TOT_CONT_NC_DEV"),
                V("VL_TOT_CONT_NC_PER") - V("VL_TOT_CRED_DESC") - V("VL_TOT_CRED_DESC_ANT"), "esperado não cumulativa do período − créditos descontados"));
            ocorrencias.Add(Comparar(consolidacao, "VL_CONT_NC_REC", contexto.Valor(consolidacao, "VL_CONT_NC_REC"),
                V("VL_TOT_CONT_NC_DEV") - V("VL_RET_NC") - V("VL_OUT_DED_NC"), "esperado devida − retenções − outras deduções"));
            ocorrencias.Add(Comparar(consolidacao, "VL_CONT_CUM_REC", contexto.Valor(consolidacao, "VL_CONT_CUM_REC"),
                V("VL_TOT_CONT_CUM_PER") - V("VL_RET_CUM") - V("VL_OUT_DED_CUM"), "esperado cumulativa − retenções − outras deduções"));
            ocorrencias.Add(Comparar(consolidacao, "VL_TOT_CONT_REC", contexto.Valor(consolidacao, "VL_TOT_CONT_REC"),
                V("VL_CONT_NC_REC") + V("VL_CONT_CUM_REC"), "esperado não cumulativa + cumulativa a recolher"));
        }
        return Resultado(ocorrencias.OfType<Ocorrencia>());
    }
}

/// <summary>Soma dos M205/M605 por campo (08/12) = valor a recolher correspondente do M200/M600.</summary>
internal sealed class ApuRecolhimento() : RegraDeValores("EFD.APU.006", Severidade.Erro, Categoria.Apuracao, Fontes.Registro("M205/M605"), "EFD.APU.005")
{
    public override ResultadoRegra Executar(ContextoValidacao contexto)
    {
        var ocorrencias = new List<Ocorrencia?>();
        foreach (var (codigo, filho) in new[] { ("M200", "M205"), ("M600", "M605") })
        {
            foreach (var consolidacao in contexto.Registros(codigo))
            {
                var recolhimentos = contexto.Filhos(consolidacao, filho).ToArray();
                foreach (var (numero, campo) in new[] { ("08", "VL_CONT_NC_REC"), ("12", "VL_CONT_CUM_REC") })
                {
                    var devido = Valor(contexto, consolidacao, campo);
                    var doCampo = recolhimentos.Where(item => contexto.Campo(item, "NUM_CAMPO") == numero).ToArray();
                    var informado = doCampo.Sum(item => Valor(contexto, item, "VL_DEBITO"));
                    if (Math.Abs(devido - informado) <= Tolerancia) { continue; }
                    // Aponta o detalhamento (M205/M605) quando existe: é nele que se informa o débito por código de receita.
                    var (alvo, campoAlvo) = doCampo.Length > 0 ? (doCampo[0], "VL_DEBITO") : (consolidacao, campo);
                    ocorrencias.Add(Nova($"Soma dos {filho} com NUM_CAMPO {numero} ({ContextoValidacao.Numero.Formatar(informado)}) difere de {campo} do {codigo} " +
                        $"({ContextoValidacao.Numero.Formatar(devido)}, linha {consolidacao.LineNumber}).", alvo, campoAlvo,
                        ContextoValidacao.Numero.Formatar(devido), ContextoValidacao.Numero.Formatar(informado)));
                }
            }
        }
        return Resultado(ocorrencias.OfType<Ocorrencia>());
    }
}

// ---------- Cruzamentos ----------

/// <summary>Bases do bloco M ≈ bases dos C170 pelo CST; só quando os demais blocos de documentos estão sem dados.</summary>
internal abstract class CrzBases(string codigo, string fonte, string[] dependencias) : RegraDeValores(codigo, Severidade.Alerta, Categoria.Cruzamento, fonte, dependencias)
{
    private static readonly string[] OutrosBlocos = ["A", "D", "F", "I", "1"];

    public override ResultadoRegra Executar(ContextoValidacao contexto)
    {
        var comDados = OutrosBlocos.Where(bloco => !contexto.BlocoSemDados(bloco)).ToArray();
        if (comDados.Length > 0) { return new([], new(Definicao.Codigo, MotivoNaoRealizada.ForaDoEscopo, comDados.Select(bloco => bloco + "001").ToArray())); }
        var ocorrencias = new List<Ocorrencia?>();
        foreach (var tributo in new[] { "PIS", "COFINS" })
        {
            var documentos = contexto.Registros("C170").Where(item => Cst(contexto.Campo(item, "CST_" + tributo)))
                .Sum(item => Valor(contexto, item, "VL_BC_" + tributo));
            ocorrencias.Add(CompararBloco(contexto, tributo, documentos));
        }
        return Resultado(ocorrencias.OfType<Ocorrencia>());
    }

    protected abstract bool Cst(string? cst);
    protected abstract Ocorrencia? CompararBloco(ContextoValidacao contexto, string tributo, decimal baseDocumentos);
}

internal sealed class CrzDebitos() : CrzBases("EFD.CRZ.001", Fontes.Registro("M210/M610 e C170"), ["EFD.DOC.001", "EFD.APU.003"])
{
    protected override bool Cst(string? cst) => cst is "01" or "02" or "03" or "04" or "05";

    protected override Ocorrencia? CompararBloco(ContextoValidacao contexto, string tributo, decimal baseDocumentos)
    {
        var codigo = tributo == "PIS" ? "M210" : "M610";
        var registros = contexto.Registros(codigo).ToArray();
        return registros.Length == 0 ? null : Comparar(registros[0], "VL_BC_CONT", registros.Sum(item => Valor(contexto, item, "VL_BC_CONT")), baseDocumentos,
            $"soma das bases dos {codigo} difere das bases dos C170 com CST de débito (01–05)");
    }
}

internal sealed class CrzCreditos() : CrzBases("EFD.CRZ.002", Fontes.Registro("M105/M505 e C170"), ["EFD.DOC.001", "EFD.APU.002"])
{
    protected override bool Cst(string? cst) => int.TryParse(cst, out var valor) && valor is >= 50 and <= 66;

    protected override Ocorrencia? CompararBloco(ContextoValidacao contexto, string tributo, decimal baseDocumentos)
    {
        var codigo = tributo == "PIS" ? "M105" : "M505";
        var registros = contexto.Registros(codigo).ToArray();
        return registros.Length == 0 && baseDocumentos == 0m ? null
            : Comparar(registros.FirstOrDefault() ?? contexto.Documento.Records[0], "VL_BC_" + tributo, registros.Sum(item => Valor(contexto, item, "VL_BC_" + tributo)), baseDocumentos,
                $"soma das bases dos {codigo} difere das bases dos C170 com CST de crédito (50–66)");
    }
}

/// <summary>Regime do 0110 coerente com os códigos de contribuição do bloco M.</summary>
internal sealed class CrzRegime() : RegraBase("EFD.CRZ.003", Severidade.Alerta, Categoria.Cruzamento, Fontes.Registro("0110"), "EFD.CMP.004")
{
    public override ResultadoRegra Executar(ContextoValidacao contexto)
    {
        var regime = contexto.Registros("0110").FirstOrDefault();
        var incidencia = regime is null ? null : contexto.Campo(regime, "COD_INC_TRIB");
        var proibidos = incidencia switch { "1" => CodigosContribuicao.Cumulativos, "2" => CodigosContribuicao.NaoCumulativos, _ => [] };
        return Resultado(contexto.Registros("M210").Concat(contexto.Registros("M610"))
            .Where(item => proibidos.Contains(contexto.Campo(item, "COD_CONT")))
            .Select(item => Nova($"COD_CONT incompatível com COD_INC_TRIB={incidencia} do 0110.", item, "COD_CONT",
                incidencia == "1" ? "não cumulativo" : "cumulativo", contexto.Campo(item, "COD_CONT"))));
    }
}

/// <summary>Catálogo efd-006-v1 completo (contracts/catalogo-regras.md).</summary>
internal static class CatalogoRegras
{
    public static IRegraValidacao[] Todas() =>
    [
        new ArqCaracteres(), new ArqFimDeLinha(), new ArqDelimitadores(), new ArqAberturaEncerramento(), new ArqRegistroDoLeiaute(),
        new Abertura0000Perfil(), new Abertura0000Periodo(), new Abertura0000Cnpj(),
        new BlcOrdem(), new BlcAberturaEncerramento(), new BlcIndicadorMovimento(), new BlcQuantidadeLinhas(), new BlcHierarquia(),
        new TotTiposRegistro(), new TotQuantidadePorTipo(), new TotLinhasBloco9(), new TotLinhasArquivo(),
        new CmpQuantidade(), new CmpObrigatorio(), new CmpFormato(), new CmpDominio(),
        new CadDocumentosParticipantes(), new CadParticipanteReferenciado(), new CadItemUnidade(), new CadContaContabil(), new CadEstabelecimentoEscrituracao(),
        new DocCalculoItem(), new DocTotalDocumento(), new DocAliquotaRegime(), new DocChaveNfe(),
        new ApuCredito(), new ApuDetalhamentoCredito(), new ApuContribuicao(), new ApuConsolidacao(), new ApuValoresARecolher(), new ApuRecolhimento(),
        new CrzDebitos(), new CrzCreditos(), new CrzRegime()
    ];
}
