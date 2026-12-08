using System.Diagnostics;

namespace Api.Agente.Tests.Fixtures;

/// <summary>Ambiente mínimo para processos filhos de teste: nenhum segredo ou configuração do pai vaza.</summary>
internal static class ChildProcessEnvironment
{
    // Nomes de variáveis não diferenciam maiúsculas no Windows ("Path", "SYSTEMROOT"); sem SystemRoot o Winsock falha (10106).
    private static readonly HashSet<string> Preserved = new(["PATH", "SystemRoot", "WINDIR", "TEMP", "TMP", "DOTNET_ROOT"], StringComparer.OrdinalIgnoreCase);

    public static void Minimize(ProcessStartInfo start)
    {
        foreach (var key in start.Environment.Keys.Where(key => !Preserved.Contains(key)).ToArray())
        {
            start.Environment.Remove(key);
        }
    }
}
