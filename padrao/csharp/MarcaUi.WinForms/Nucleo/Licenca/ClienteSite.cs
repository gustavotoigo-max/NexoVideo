using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MarcaUi.Licenca;

/// <summary>Sem internet, site fora do ar ou resposta inesperada (tentar de novo depois).</summary>
public sealed class SemComunicacao(string mensagem) : Exception(mensagem);

/// <summary>O site respondeu e recusou (chave errada, revogada, limite de computadores...).</summary>
public sealed class Recusa(string codigo, string mensagem) : Exception(mensagem)
{
    public string Codigo { get; } = codigo;
}

/// <summary>Chamadas do contrato de ativação do site.</summary>
public interface IClienteSite
{
    Task<JsonObject> AtivarAsync(object corpo, CancellationToken ct = default);
    Task<JsonObject> RevalidarAsync(object corpo, CancellationToken ct = default);
}

public sealed class ClienteSite(string site) : IClienteSite
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    /// <summary>Textos das recusas do site (iguais aos de marca_ui/licenca.py).</summary>
    public static readonly IReadOnlyDictionary<string, string> Mensagens = new Dictionary<string, string>
    {
        ["INVALID_LICENSE_KEY"] = "Chave não encontrada. Confira a chave em Minha conta, no site.",
        ["INVALID_EMAIL"] = "Este e-mail não é o da licença. Use o e-mail da sua conta no site.",
        ["INVALID_SOFTWARE"] = "Esta chave é de outro programa.",
        ["SOFTWARE_MISMATCH"] = "Esta chave é de outro programa.",
        ["LICENSE_PRODUCT_MISSING"] = "Esta chave é de outro programa.",
        ["LICENSE_APP_MISMATCH"] = "Esta chave é de outro programa.",
        ["LICENSE_REVOKED"] = "Esta licença foi cancelada.",
        ["LICENSE_EXPIRED"] = "Esta licença venceu. Obtenha uma nova no site.",
        ["INVALID_LICENSE_STATUS"] = "Esta licença não está ativa.",
        ["ACTIVATION_LIMIT_REACHED"] = "A licença já está ativada no número máximo de computadores. Libere um computador em Minha conta, no site.",
        ["INVALID_ACTIVATION"] = "A ativação deste computador foi removida no site. Ative de novo.",
        ["MACHINE_MISMATCH"] = "A licença pertence a outro computador.",
    };

    public Task<JsonObject> AtivarAsync(object corpo, CancellationToken ct = default) => EnviarAsync("/api/ativar", corpo, ct);
    public Task<JsonObject> RevalidarAsync(object corpo, CancellationToken ct = default) => EnviarAsync("/api/revalidar", corpo, ct);

    private async Task<JsonObject> EnviarAsync(string caminho, object corpo, CancellationToken ct)
    {
        string texto;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, site.TrimEnd('/') + caminho) { Content = JsonContent.Create(corpo) };
            req.Headers.UserAgent.ParseAdd("MarcaUi-Licenca");
            using var resp = await Http.SendAsync(req, ct).ConfigureAwait(false);
            if ((int)resp.StatusCode >= 500) throw new SemComunicacao($"O site respondeu com erro {(int)resp.StatusCode}.");
            texto = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
        catch (HttpRequestException e) { throw new SemComunicacao(e.Message); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new SemComunicacao("O site demorou para responder."); }
        JsonObject? r;
        try { r = JsonNode.Parse(texto) as JsonObject; }
        catch (JsonException) { throw new SemComunicacao("Resposta inesperada do site."); }
        if (r is null) throw new SemComunicacao("Resposta inesperada do site.");
        if (r["ok"]?.GetValueKind() != JsonValueKind.True)
        {
            var codigo = Texto(r["code"]) ?? "DENIED";
            throw new Recusa(codigo, Mensagens.TryGetValue(codigo, out var m) ? m : Texto(r["message"]) ?? "O site recusou a licença.");
        }
        return r;
    }

    internal static string? Texto(JsonNode? no) =>
        no is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;
}
