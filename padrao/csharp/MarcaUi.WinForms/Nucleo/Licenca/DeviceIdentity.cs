// Portado de FbRecovery.Licensing (cliente do servidor NPAPcore), generalizado para qualquer programa Nexotool.
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace MarcaUi.Licenca;

/// <summary>
/// Identificador estável do computador enviado ao servidor (que guarda só o SHA-256 dele).
/// Base: MachineGuid do Windows (muda só se o Windows for reinstalado), combinado com o produto.
/// </summary>
public sealed record DeviceIdentity(string Id, string Label)
{
    public static DeviceIdentity ForThisMachine(string productId, string programa)
    {
        var raw = ReadMachineGuid() ?? FallbackId(programa);
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"npap|{productId}|{raw}"))).ToLowerInvariant();
        return new DeviceIdentity(id, Environment.MachineName);
    }

    private static string? ReadMachineGuid()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                using var key = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine,
                    Microsoft.Win32.RegistryView.Registry64).OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
                return key?.GetValue("MachineGuid") as string;
            }
            foreach (var f in new[] { "/etc/machine-id", "/var/lib/dbus/machine-id" })
                if (File.Exists(f)) return File.ReadAllText(f).Trim();
        }
        catch { /* sem permissão: usa o substituto */ }
        return null;
    }

    /// <summary>Sem MachineGuid: gera um identificador aleatório e guarda junto das configurações do usuário.</summary>
    private static string FallbackId(string programa)
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), programa, "aparelho.id");
        try
        {
            if (File.Exists(path)) return File.ReadAllText(path).Trim();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var id = Guid.NewGuid().ToString("N");
            File.WriteAllText(path, id);
            return id;
        }
        catch { return Environment.MachineName + "|" + Environment.UserName; }
    }
}
