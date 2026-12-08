using System.Text;

namespace Api.Agente.Validacao;

/// <summary>
/// AA003: entrada textual da SOFIA para o leitor SPED. O texto já decodificado é convertido para ISO-8859-1
/// sem substituição: caractere fora do Latin-1 falha (SPED_TEXT_NOT_LATIN1), nunca vira "?".
/// CRLF, campos vazios, espaços e ordem chegam ao leitor exatamente como recebidos, com as mesmas regras lexicais
/// do upload. O hash calculado pelo leitor é do texto transportado, não do arquivo original (origem sofia_text).
/// </summary>
internal static class SofiaSpedText
{
    public const string Origem = "sofia_text";
    public const string TextoNaoLatin1 = "SPED_TEXT_NOT_LATIN1";

    private static readonly Encoding Latin1Estrito = Encoding.GetEncoding("iso-8859-1", EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback);

    /// <summary>Bytes Latin-1 do texto para o mesmo <see cref="ISpedParser"/> do upload.</summary>
    public static MemoryStream ParaStream(string texto)
    {
        ArgumentNullException.ThrowIfNull(texto);
        // BOM (U+FEFF) não existe em Latin-1: cai na mesma falha, sem remoção silenciosa.
        try
        {
            return new MemoryStream(Latin1Estrito.GetBytes(texto), writable: false);
        }
        catch (EncoderFallbackException)
        {
            throw new SpedReadException(TextoNaoLatin1, LinhaDoPrimeiroInvalido(texto));
        }
    }

    private static int LinhaDoPrimeiroInvalido(string texto)
    {
        var linha = 1;
        foreach (var caractere in texto)
        {
            if (caractere > 'ÿ') { return linha; }
            if (caractere == '\n') { linha++; }
        }

        return linha;
    }
}
