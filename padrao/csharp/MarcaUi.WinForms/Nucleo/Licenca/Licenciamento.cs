// Licença dos programas Nexotool: ativação com e-mail e chave no site Nexotool (mesmas regras de marca_ui/licenca.py).
using System.IO;

namespace MarcaUi.Licenca;

/// <summary>
/// Monta a <see cref="LicencaSite"/> de um programa. Só a versão Nexotool pede licença
/// (decisão de 16/12/2026); a Datarestore abre livre — veja <see cref="Exigida"/>.
/// Contrato: <c>docs/CONTRATO-ATIVACAO.md</c> do win-portal (<c>/api/ativar</c> e <c>/api/revalidar</c>).
/// Endereço do site: variável NEXOTOOL_SITE ou <see cref="SitePadrao"/>.
/// </summary>
public static class Licenciamento
{
    public const string SitePadrao = "https://win-portal.vercel.app";

    /// <summary>Endereço aberto no navegador: o login do site vale só no domínio principal.</summary>
    public const string SitePaginasPadrao = "https://www.nexotool.com.br";

    /// <summary>Identificador do contrato (o mesmo dos outros programas da loja; não muda).</summary>
    public const string AppId = "com.winportal.windowssoftware";

    /// <summary>Chave pública Ed25519 do site (a mesma que assina as atualizações).</summary>
    public const string ChavePublicaSite = Atualizacao.ChavePublicaPortal;

    public const int DiasOffline = 30;

    /// <summary>A licença só é exigida na marca Nexotool.</summary>
    public static bool Exigida => Padrao.MarcaDaCompilacao == "nexotool";

    public static string Site
    {
        get
        {
            var s = Environment.GetEnvironmentVariable("NEXOTOOL_SITE")?.Trim();
            return (string.IsNullOrEmpty(s) ? SitePadrao : s).TrimEnd('/');
        }
    }

    public static string SitePaginas
    {
        get
        {
            var s = Environment.GetEnvironmentVariable("NEXOTOOL_SITE")?.Trim();
            return (string.IsNullOrEmpty(s) ? SitePaginasPadrao : s).TrimEnd('/');
        }
    }

    /// <summary>Página do programa no site (onde se obtém a licença com cupom).</summary>
    public static string PaginaDoProduto(string produtoId) => $"{SitePaginas}/pt/solucoes/{produtoId}";

    /// <summary>Minha conta: mostra a chave e os computadores ativados.</summary>
    public static string PaginaDaConta => $"{SitePaginas}/pt/dashboard";

    /// <summary>Licença do programa. produtoId = id do produto no site (lib/products.js).</summary>
    public static LicencaSite Criar(string produtoId, string programa) =>
        new(produtoId, programa, Atualizacao.VersaoAtual.ToString(3), new ClienteSite(Site), ArquivoLicenca.Padrao(produtoId));

    public static void AbrirNoNavegador(string url)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }
}
