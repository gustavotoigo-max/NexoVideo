// Licença dos programas Nexotool: conta do site, login pelo navegador e sessão única no servidor NPAPcore.
using System.IO;

namespace MarcaUi.Licenca;

/// <summary>
/// Monta o <see cref="LicenseGuard"/> de um programa. Só a versão Nexotool pede licença
/// (decisão de 16/12/2026); a Datarestore abre livre — veja <see cref="Exigida"/>.
/// Endereço do servidor, nesta ordem: variável NEXOTOOL_SERVIDOR, arquivo %LOCALAPPDATA%\&lt;programa&gt;\servidor.txt
/// ou <see cref="ServidorPadrao"/>.
/// </summary>
public static class Licenciamento
{
    /// <summary>Enquanto não há VPS, o servidor roda na VM publicada pelo Tailscale Funnel (o mesmo do FbRecovery).</summary>
    public const string ServidorPadrao = "https://npapcore.tailb8963f.ts.net/";

    /// <summary>Endereço da página da conta no site, para "Comprar / ativar com cupom".</summary>
    public const string SiteConta = "https://win-portal.vercel.app/pt/conta";

    /// <summary>A licença só é exigida na marca Nexotool.</summary>
    public static bool Exigida => Padrao.MarcaDaCompilacao == "nexotool";

    public static Uri Servidor(string programa)
    {
        if (Interpretar(Environment.GetEnvironmentVariable("NEXOTOOL_SERVIDOR"), out var u)) return u;
        try
        {
            var arq = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), programa, "servidor.txt");
            if (File.Exists(arq) && Interpretar(File.ReadAllText(arq), out u)) return u;
        }
        catch { }
        return new Uri(ServidorPadrao);
    }

    /// <summary>Aceita "192.168.0.50:5080", "http://..." ou "https://...". Sempre termina com "/".</summary>
    public static bool Interpretar(string? texto, out Uri uri)
    {
        uri = null!;
        var t = texto?.Trim();
        if (string.IsNullOrEmpty(t)) return false;
        if (!t.Contains("://", StringComparison.Ordinal)) t = "http://" + t;
        if (!t.EndsWith('/')) t += "/";
        if (!Uri.TryCreate(t, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https")) return false;
        uri = u;
        return true;
    }

    /// <summary>Guarda de licença do programa. produtoId = id do produto no site (lib/products.js) e em npap.product.</summary>
    public static LicenseGuard Criar(string produtoId, string programa) => new(
        new NpapClient(Servidor(programa), produtoId, Atualizacao.VersaoAtual.ToString(3)),
        DpapiTokenStore.Default(programa),
        DeviceIdentity.ForThisMachine(produtoId, programa),
        programa);

    public static void AbrirNoNavegador(string url)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }
}
