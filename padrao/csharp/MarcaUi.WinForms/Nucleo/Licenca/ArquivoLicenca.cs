using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace MarcaUi.Licenca;

/// <summary>Onde a resposta assinada do site fica entre uma abertura e outra do programa.</summary>
public interface IArquivoLicenca
{
    string? Carregar();
    void Salvar(string json);
    void Apagar();
}

/// <summary>Só na memória (testes).</summary>
public sealed class ArquivoNaMemoria : IArquivoLicenca
{
    private string? _valor;
    public string? Carregar() => _valor;
    public void Salvar(string json) => _valor = json;
    public void Apagar() => _valor = null;
}

/// <summary>
/// %LOCALAPPDATA%\Nexotool\Licencas\&lt;produto&gt;.dat, cifrado com DPAPI (só o mesmo usuário do Windows lê).
/// O mesmo arquivo e a mesma cifra da biblioteca Python (marca_ui/licenca.py). Fora do Windows fica sem cifra.
/// </summary>
public sealed class ArquivoLicenca(string caminho, string produtoId) : IArquivoLicenca
{
    private readonly byte[] _entropia = Encoding.UTF8.GetBytes($"Nexotool|{produtoId}|licenca|v1");

    public string Caminho => caminho;

    public static string Pasta => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Nexotool", "Licencas");

    public static ArquivoLicenca Padrao(string produtoId) => new(Path.Combine(Pasta, produtoId + ".dat"), produtoId);

    public string? Carregar()
    {
        try
        {
            if (!File.Exists(caminho)) return null;
            var dados = File.ReadAllBytes(caminho);
            if (OperatingSystem.IsWindows()) dados = ProtectedData.Unprotect(dados, _entropia, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(dados);
        }
        catch { return null; }   // corrompido ou de outro usuário: pede a chave de novo
    }

    public void Salvar(string json)
    {
        var dados = Encoding.UTF8.GetBytes(json);
        if (OperatingSystem.IsWindows()) dados = ProtectedData.Protect(dados, _entropia, DataProtectionScope.CurrentUser);
        Directory.CreateDirectory(Path.GetDirectoryName(caminho)!);
        var tmp = caminho + ".tmp";
        File.WriteAllBytes(tmp, dados);
        File.Move(tmp, caminho, overwrite: true);
    }

    public void Apagar()
    {
        try { if (File.Exists(caminho)) File.Delete(caminho); } catch { }
    }
}
