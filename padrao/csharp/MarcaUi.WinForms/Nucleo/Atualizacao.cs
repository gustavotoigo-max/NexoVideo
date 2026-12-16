using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

namespace MarcaUi;

/// <summary>Mensagem pronta para mostrar ao usuário.</summary>
public sealed class ErroAtualizacao(string mensagem) : Exception(mensagem);

public sealed record ArquivoAtualizacao(string Nome, string Url, long Tamanho, string Sha256);

public sealed record VersaoNova(Version Numero, string NovidadesUrl, ArquivoAtualizacao Instalador, ArquivoAtualizacao? Portatil);

/// <summary>
/// De onde vêm as versões. Nexotool: manifesto assinado do site (/api/atualizacoes/&lt;Executavel&gt;).
/// Datarestore: releases públicos vX.Y.Z do repositório de downloads do software.
/// </summary>
public sealed record CanalAtualizacao(string Marca, string Executavel, string RepositorioDownloads = "")
{
    public static CanalAtualizacao DaCompilacao(string executavel, string repositorioDownloadsDatarestore)
    {
        var c = new CanalAtualizacao(Padrao.MarcaDaCompilacao, executavel, repositorioDownloadsDatarestore);
        if (c.Marca == "datarestore" && string.IsNullOrWhiteSpace(repositorioDownloadsDatarestore))
            throw new ArgumentException("A versão Datarestore precisa do repositório público de downloads.");
        return c;
    }
}

/// <summary>
/// Atualização automática igual em todos os softwares (espelha marca_ui/atualizacao.py e o UpdateService do portal).
/// O arquivo baixado só é executado se o SHA-256 conferir; o manifesto Nexotool só é aceito com assinatura Ed25519 válida.
/// </summary>
public static class Atualizacao
{
    public const string Portal = "https://win-portal.vercel.app";
    public const string ChavePublicaPortal = "MCowBQYDK2VwAyEAC+1kqNJbb/JCHz/x8RP64ch6D+J1jE/lTisaei7rPWs=";
    public const string TipoManifesto = "winportal-update-v1";

    private static readonly Lazy<HttpClient> Http = new(() =>
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("marca-ui-atualizador");
        return h;
    });

    public static Version VersaoAtual =>
        System.Reflection.Assembly.GetEntryAssembly()?.GetName().Version is { } v ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : new Version(0, 0, 0);

    public static bool Instalado =>
        Directory.EnumerateFiles(AppContext.BaseDirectory, "unins*.exe").Any();

    public static Version? Numeros(string? texto)
    {
        var m = Regex.Match(texto ?? "", @"^v?(\d+)\.(\d+)\.(\d+)$");
        return m.Success ? new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value)) : null;
    }

    // ------------------------------------------------------------------ JSON canônico e assinatura
    public static string JsonCanonico(JsonNode? no)
    {
        var sb = new StringBuilder();
        Escrever(sb, no);
        return sb.ToString();
    }

    private static void Escrever(StringBuilder sb, JsonNode? no)
    {
        switch (no)
        {
            case null: sb.Append("null"); return;
            case JsonObject o:
                sb.Append('{');
                var primeiro = true;
                foreach (var p in o.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    if (!primeiro) sb.Append(',');
                    primeiro = false;
                    Texto(sb, p.Key);
                    sb.Append(':');
                    Escrever(sb, p.Value);
                }
                sb.Append('}');
                return;
            case JsonArray a:
                sb.Append('[');
                for (var i = 0; i < a.Count; i++) { if (i > 0) sb.Append(','); Escrever(sb, a[i]); }
                sb.Append(']');
                return;
            case JsonValue v:
                if (!v.TryGetValue<JsonElement>(out var e)) e = JsonDocument.Parse(v.ToJsonString()).RootElement;
                switch (e.ValueKind)
                {
                    case JsonValueKind.String: Texto(sb, e.GetString()!); return;
                    case JsonValueKind.True: sb.Append("true"); return;
                    case JsonValueKind.False: sb.Append("false"); return;
                    case JsonValueKind.Null: sb.Append("null"); return;
                    default: sb.Append(e.GetRawText()); return;
                }
        }
    }

    // Mesmo escape de JSON.stringify / json.dumps(ensure_ascii=False): só aspas, barra invertida e controles.
    private static void Texto(StringBuilder sb, string s)
    {
        sb.Append('"');
        foreach (var ch in s)
        {
            switch (ch)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\b': sb.Append("\\b"); break;
                case '\f': sb.Append("\\f"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (ch < 0x20) sb.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                    else sb.Append(ch);
                    break;
            }
        }
        sb.Append('"');
    }

    public static bool AssinaturaValida(JsonObject manifesto, string assinaturaBase64, string chavePublicaBase64 = ChavePublicaPortal)
    {
        try
        {
            var chave = (Ed25519PublicKeyParameters)PublicKeyFactory.CreateKey(Convert.FromBase64String(chavePublicaBase64));
            var msg = Encoding.UTF8.GetBytes(JsonCanonico(manifesto));
            var v = new Ed25519Signer();
            v.Init(false, chave);
            v.BlockUpdate(msg, 0, msg.Length);
            return v.VerifySignature(Convert.FromBase64String(assinaturaBase64));
        }
        catch { return false; }
    }

    // ------------------------------------------------------------------ leitura das respostas
    private static string? Str(JsonObject o, string k) => o[k] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static ArquivoAtualizacao? Arquivo(JsonNode? no)
    {
        if (no is not JsonObject o) return null;
        var sha = Str(o, "sha256")?.ToLowerInvariant();
        var url = Str(o, "url");
        if (url is null || sha is null || !Regex.IsMatch(sha, "^[0-9a-f]{64}$")) return null;
        var tamanho = o["size"] is JsonValue t && t.TryGetValue<long>(out var n) ? n : 0;
        return new ArquivoAtualizacao(Str(o, "name") ?? "", url, tamanho, sha);
    }

    public static VersaoNova? DoManifesto(JsonObject resposta, string executavel, Version atual, string chavePublica = ChavePublicaPortal)
    {
        if (resposta["manifest"] is not JsonObject manifesto || Str(resposta, "signature") is not { } assinatura ||
            !AssinaturaValida(manifesto, assinatura, chavePublica))
            throw new ErroAtualizacao("A resposta do servidor de atualizações não tem uma assinatura válida.");
        if (Str(manifesto, "kind") != TipoManifesto || !string.Equals(Str(manifesto, "executable"), executavel, StringComparison.OrdinalIgnoreCase))
            throw new ErroAtualizacao("O servidor de atualizações respondeu por outro aplicativo.");
        if (manifesto["latest"] is not JsonObject ultima) return null;
        if (Numeros(Str(ultima, "version")) is not { } nova || nova <= atual) return null;
        return Arquivo(ultima["installer"]) is { } inst ? new VersaoNova(nova, Str(ultima, "notes_url") ?? "", inst, Arquivo(ultima["portable"])) : null;
    }

    public static VersaoNova? DosReleases(JsonArray releases, string executavel, Version atual)
    {
        (Version n, JsonObject r)? melhor = null;
        foreach (var no in releases)
        {
            if (no is not JsonObject r) continue;
            if (r["draft"]?.GetValue<bool>() == true || r["prerelease"]?.GetValue<bool>() == true) continue;
            if (Numeros(Str(r, "tag_name")) is not { } n || n <= atual) continue;
            if (melhor is null || n > melhor.Value.n) melhor = (n, r);
        }
        if (melhor is not { } m) return null;

        ArquivoAtualizacao? Anexo(string nome)
        {
            foreach (var a in m.r["assets"] as JsonArray ?? [])
            {
                if (a is not JsonObject o || Str(o, "name") != nome) continue;
                var d = Regex.Match(Str(o, "digest") ?? "", "^sha256:([0-9a-fA-F]{64})$");
                var url = Str(o, "browser_download_url");
                if (!d.Success || url is null) return null;
                var tam = o["size"] is JsonValue t && t.TryGetValue<long>(out var x) ? x : 0;
                return new ArquivoAtualizacao(nome, url, tam, d.Groups[1].Value.ToLowerInvariant());
            }
            return null;
        }

        return Anexo($"{executavel}-Setup.exe") is { } inst
            ? new VersaoNova(m.n, Str(m.r, "html_url") ?? "", inst, Anexo($"{executavel}.exe"))
            : null;
    }

    // ------------------------------------------------------------------ rede
    /// <summary>Versão nova ou null. Erros de rede sobem como exceção: quem chama decide calar.</summary>
    public static async Task<VersaoNova?> VerificarAsync(CanalAtualizacao canal, Version atual, CancellationToken cancelar = default)
    {
        using var limite = CancellationTokenSource.CreateLinkedTokenSource(cancelar);
        limite.CancelAfter(TimeSpan.FromSeconds(20));
        if (canal.Marca == "nexotool")
        {
            var url = $"{Portal}/api/atualizacoes/{Uri.EscapeDataString(canal.Executavel)}?versao={atual}";
            var corpo = JsonNode.Parse(await Http.Value.GetStringAsync(url, limite.Token)) as JsonObject
                        ?? throw new ErroAtualizacao("Resposta inválida do servidor de atualizações.");
            return DoManifesto(corpo, canal.Executavel, atual);
        }
        var api = $"https://api.github.com/repos/{canal.RepositorioDownloads}/releases?per_page=30";
        var lista = JsonNode.Parse(await Http.Value.GetStringAsync(api, limite.Token)) as JsonArray
                    ?? throw new ErroAtualizacao("Resposta inválida do GitHub.");
        return DosReleases(lista, canal.Executavel, atual);
    }

    /// <summary>Baixa o instalador (ou o executável avulso, se o programa não foi instalado) e confere o SHA-256.</summary>
    public static async Task<string> BaixarAsync(VersaoNova versao, string executavel, IProgress<double>? progresso, CancellationToken cancelar = default)
    {
        var arq = Instalado || versao.Portatil is null ? versao.Instalador : versao.Portatil;
        var pasta = Path.Combine(Path.GetTempPath(), "MarcaUi", "Atualizacoes", $"{executavel}-{versao.Numero}");
        Directory.CreateDirectory(pasta);
        var destino = Path.Combine(pasta, arq.Nome);
        var parcial = destino + ".part";
        using (var resp = await Http.Value.GetAsync(arq.Url, HttpCompletionOption.ResponseHeadersRead, cancelar))
        {
            resp.EnsureSuccessStatusCode();
            var total = resp.Content.Headers.ContentLength ?? arq.Tamanho;
            await using var origem = await resp.Content.ReadAsStreamAsync(cancelar);
            await using var arquivo = new FileStream(parcial, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buf = new byte[1 << 16];
            long feito = 0;
            int lidos;
            while ((lidos = await origem.ReadAsync(buf, cancelar)) > 0)
            {
                await arquivo.WriteAsync(buf.AsMemory(0, lidos), cancelar);
                sha.AppendData(buf, 0, lidos);
                feito += lidos;
                if (total > 0) progresso?.Report((double)feito / total);
            }
            if (Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant() != arq.Sha256)
            {
                arquivo.Close();
                File.Delete(parcial);
                throw new ErroAtualizacao("O arquivo baixado não confere com a versão publicada. Tente de novo mais tarde.");
            }
        }
        File.Move(parcial, destino, overwrite: true);
        return destino;
    }

    /// <summary>Inicia a atualização. True = o programa deve fechar agora (a versão nova reabre).</summary>
    public static bool Aplicar(string baixado)
    {
        if (Instalado || baixado.EndsWith("-Setup.exe", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                Process.Start(new ProcessStartInfo(baixado, "/SILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /RELAUNCH") { UseShellExecute = true });
                return true;
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return false; } // permissão recusada
        }
        var atual = Environment.ProcessPath ?? throw new InvalidOperationException("Caminho do executável desconhecido.");
        var antigo = atual + ".old";
        if (File.Exists(antigo)) File.Delete(antigo);
        File.Move(atual, antigo);
        try { File.Copy(baixado, atual, overwrite: false); }
        catch { File.Move(antigo, atual); throw; }
        Process.Start(new ProcessStartInfo(atual) { UseShellExecute = false, WorkingDirectory = AppContext.BaseDirectory });
        return true;
    }

    /// <summary>Apaga o .old deixado pela atualização do executável avulso.</summary>
    public static void LimparVersaoAnterior()
    {
        try { if (Environment.ProcessPath is { } p && File.Exists(p + ".old")) File.Delete(p + ".old"); } catch { }
    }
}
