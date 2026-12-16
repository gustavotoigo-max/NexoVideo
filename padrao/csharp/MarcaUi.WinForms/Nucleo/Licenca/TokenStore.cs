// Portado de FbRecovery.Licensing (cliente do servidor NPAPcore), generalizado para qualquer programa Nexotool.
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace MarcaUi.Licenca;

/// <summary>Onde o refresh token fica entre uma abertura e outra do programa.</summary>
public interface ITokenStore
{
    string? Load();
    void Save(string refreshToken);
    void Clear();
}

/// <summary>Só na memória (testes, ou quando não se quer lembrar o login).</summary>
public sealed class MemoryTokenStore : ITokenStore
{
    private string? _value;
    public string? Load() => _value;
    public void Save(string refreshToken) => _value = refreshToken;
    public void Clear() => _value = null;
}

/// <summary>
/// Arquivo em %LOCALAPPDATA%\&lt;programa&gt;\sessao.dat, cifrado com DPAPI (só o mesmo usuário do Windows,
/// no mesmo computador, consegue ler). Fora do Windows não grava nada (cai para a memória).
/// </summary>
public sealed class DpapiTokenStore(string path, string programa) : ITokenStore
{
    private readonly byte[] Entropy = Encoding.UTF8.GetBytes(programa + "|NPAPcore|refresh-token|v1");
    private readonly MemoryTokenStore _fallback = new();

    public static DpapiTokenStore Default(string programa) => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), programa, "sessao.dat"), programa);

    public string? Load()
    {
        if (!OperatingSystem.IsWindows()) return _fallback.Load();
        try
        {
            if (!File.Exists(path)) return null;
            var clear = ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(clear);
        }
        catch { Clear(); return null; }   // corrompido ou de outro usuário: pede login de novo
    }

    public void Save(string refreshToken)
    {
        if (!OperatingSystem.IsWindows()) { _fallback.Save(refreshToken); return; }
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var data = ProtectedData.Protect(Encoding.UTF8.GetBytes(refreshToken), Entropy, DataProtectionScope.CurrentUser);
        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, data);
        File.Move(tmp, path, overwrite: true);
    }

    public void Clear()
    {
        _fallback.Clear();
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
