using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace MarcaUi.Licenca;

/// <summary>
/// Como o programa identifica o computador (o site guarda só hashes). Mesmas regras de marca_ui/licenca.py:
/// <list type="bullet">
/// <item><see cref="Identidade.Id"/>: SHA-256 de três peças (MachineGuid, UUID da placa-mãe, série do disco do sistema);</item>
/// <item><see cref="Identidade.Legado"/>: o id antigo (só MachineGuid), para o site migrar ativações de antes de 18/12/2026;</item>
/// <item><see cref="Identidade.Pecas"/>: hash de cada peça, para o site aceitar a troca de uma peça sem mudar a placa-mãe.</item>
/// </list>
/// </summary>
public sealed record Identidade(string Id, string? Legado = null, IReadOnlyDictionary<string, string>? Pecas = null);

public static class Computador
{
    /// <summary>Id do computador (formato novo, de três peças).</summary>
    public static string Id() => Identidade().Id;

    public static Identidade Identidade()
    {
        var app = Licenciamento.AppId;
        var guid = MachineGuid() ?? Substituto();
        var placa = UuidDaPlaca() ?? "";
        var disco = SerieDoDisco() ?? "";
        var pecas = new Dictionary<string, string> { ["guid"] = Hash($"{app}|guid|{guid}") };
        if (placa.Length > 0) pecas["board"] = Hash($"{app}|board|{placa}");
        if (disco.Length > 0) pecas["disk"] = Hash($"{app}|disk|{disco}");
        return new Identidade(Hash($"{app}|v2|{guid}|{placa}|{disco}"), Hash($"{app}|{guid}"), pecas);
    }

    private static string Hash(string texto) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(texto))).ToLowerInvariant();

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

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint GetSystemFirmwareTable(uint provedor, uint id, byte[]? buffer, uint tamanho);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetVolumeInformationW(string raiz, IntPtr nome, uint tamNome, out uint serie,
        IntPtr maxComp, IntPtr flags, IntPtr sistema, uint tamSistema);

    /// <summary>UUID do sistema na tabela SMBIOS (tipo 1): hexadecimal maiúsculo dos 16 bytes como estão na tabela.</summary>
    private static string? UuidDaPlaca()
    {
        try
        {
            if (!OperatingSystem.IsWindows()) return null;
            const uint rsmb = 0x52534D42; // 'RSMB'
            var n = GetSystemFirmwareTable(rsmb, 0, null, 0);
            if (n == 0) return null;
            var buf = new byte[n];
            if (GetSystemFirmwareTable(rsmb, 0, buf, n) != n || n < 8) return null;
            var tamanho = (int)Math.Min(BitConverter.ToUInt32(buf, 4), (uint)(n - 8));
            return UuidSmbios(buf.AsSpan(8, tamanho));
        }
        catch { return null; }
    }

    /// <summary>Procura a estrutura tipo 1 (System Information) e devolve o UUID (offset 8, 16 bytes).</summary>
    public static string? UuidSmbios(ReadOnlySpan<byte> tabela)
    {
        var i = 0;
        while (i + 4 <= tabela.Length)
        {
            int tipo = tabela[i], tam = tabela[i + 1];
            if (tam < 4) return null;
            if (tipo == 1)
            {
                if (tam < 0x19 || i + 24 > tabela.Length) return null;
                var u = tabela.Slice(i + 8, 16);
                var zeros = true; var uns = true;
                foreach (var b in u) { zeros &= b == 0; uns &= b == 0xFF; }
                return zeros || uns ? null : Convert.ToHexString(u);
            }
            if (tipo == 127) return null;
            var j = i + tam;
            while (j + 1 < tabela.Length && !(tabela[j] == 0 && tabela[j + 1] == 0)) j++;
            i = j + 2;
        }
        return null;
    }

    /// <summary>Número de série do volume do Windows (muda ao formatar), em hexadecimal com 8 dígitos.</summary>
    private static string? SerieDoDisco()
    {
        try
        {
            if (!OperatingSystem.IsWindows()) return null;
            var raiz = (Environment.GetEnvironmentVariable("SystemDrive") is { Length: > 0 } d ? d : "C:") + "\\";
            return GetVolumeInformationW(raiz, IntPtr.Zero, 0, out var serie, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0) && serie != 0
                ? serie.ToString("X8") : null;
        }
        catch { return null; }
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
