using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace MarcaUi.Licenca;

/// <summary>
/// Identificador do computador enviado ao site (SHA-256 do MachineGuid do Windows, como nos outros programas da loja
/// e em marca_ui/licenca.py). Muda só se o Windows for reinstalado.
/// </summary>
public static class Computador
{
    public static string Id()
    {
        var bruto = MachineGuid() ?? Substituto();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{Licenciamento.AppId}|{bruto}"))).ToLowerInvariant();
    }

    public static string Nome => Environment.MachineName;

    public static Dictionary<string, string> Sistema() => new()
    {
        ["os"] = RuntimeInformation.OSDescription,
        ["arch"] = RuntimeInformation.OSArchitecture.ToString(),
        ["dotnet"] = Environment.Version.ToString(),
    };

    private static string? MachineGuid()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                using var chave = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine,
                    Microsoft.Win32.RegistryView.Registry64).OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
                return chave?.GetValue("MachineGuid") as string;
            }
            foreach (var f in new[] { "/etc/machine-id", "/var/lib/dbus/machine-id" })
                if (File.Exists(f)) return File.ReadAllText(f).Trim();
        }
        catch { /* sem permissão: usa o substituto */ }
        return null;
    }

    /// <summary>Sem MachineGuid: identificador aleatório guardado junto das licenças (o mesmo arquivo do Python).</summary>
    private static string Substituto()
    {
        var arq = Path.Combine(ArquivoLicenca.Pasta, "computador.id");
        try
        {
            if (File.Exists(arq)) return File.ReadAllText(arq).Trim();
            Directory.CreateDirectory(ArquivoLicenca.Pasta);
            var novo = Guid.NewGuid().ToString("N");
            File.WriteAllText(arq, novo);
            return novo;
        }
        catch { return Environment.MachineName; }
    }
}
