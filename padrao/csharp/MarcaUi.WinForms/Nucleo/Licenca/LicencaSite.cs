using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MarcaUi.Licenca;

public enum EstadoLicenca
{
    /// <summary>Precisa do e-mail e da chave (primeira vez, licença removida ou recusada pelo site).</summary>
    Ativar,
    /// <summary>Licença assinada válida e dentro do prazo sem internet (30 dias desde a última validação).</summary>
    Autorizado,
    /// <summary>Licença salva, mas o prazo sem internet acabou e o site não respondeu.</summary>
    SemComunicacao,
}

public sealed record SituacaoLicenca(EstadoLicenca Estado, string Mensagem, string? Codigo = null);

/// <summary>
/// Mantém o programa liberado pela licença do site (contrato docs/CONTRATO-ATIVACAO.md do win-portal):
/// <list type="bullet">
/// <item>ativação única com e-mail e chave (<c>POST /api/ativar</c>), resposta assinada (Ed25519) guardada cifrada;</item>
/// <item>a cada abertura confere assinatura, produto e computador e revalida em segundo plano (<c>POST /api/revalidar</c>);</item>
/// <item>sem internet, continua liberado até <c>offline_max_days</c> (30) desde a última validação;</item>
/// <item>licença revogada, vencida ou removida do computador no site: pede a chave de novo.</item>
/// </list>
/// Mesmas regras e textos de marca_ui/licenca.py. <see cref="Mudou"/> pode chegar de outra thread.
/// </summary>
public sealed class LicencaSite
{
    /// <summary>Recusas da revalidação que encerram a licença neste computador (as demais contam como falta de rede).</summary>
    public static readonly IReadOnlySet<string> RecusasDefinitivas = new HashSet<string>
    {
        "LICENSE_REVOKED", "LICENSE_EXPIRED", "INVALID_LICENSE_STATUS", "INVALID_ACTIVATION", "MACHINE_MISMATCH",
        "INVALID_EMAIL", "SOFTWARE_MISMATCH", "LICENSE_PRODUCT_MISSING", "LICENSE_APP_MISMATCH", "INVALID_SOFTWARE",
    };

    private const string PecaChave = "Informe o e-mail e a chave da licença.";

    private readonly IClienteSite _site;
    private readonly IArquivoLicenca _arquivo;
    private readonly string _computador;
    private readonly Func<DateTimeOffset> _agora;
    private readonly string _chavePublica;
    private readonly SemaphoreSlim _trava = new(1, 1);
    private JsonObject? _resposta;

    public LicencaSite(string produtoId, string programa, string versao, IClienteSite site, IArquivoLicenca arquivo,
        string? computador = null, Func<DateTimeOffset>? agora = null, string? chavePublica = null)
    {
        ProdutoId = produtoId; Programa = programa; Versao = versao;
        _site = site; _arquivo = arquivo;
        _computador = computador ?? Computador.Id();
        _agora = agora ?? (() => DateTimeOffset.UtcNow);
        _chavePublica = chavePublica ?? Licenciamento.ChavePublicaSite;
    }

    public string ProdutoId { get; }
    public string Programa { get; }
    public string Versao { get; }
    public SituacaoLicenca Situacao { get; private set; } = new(EstadoLicenca.Ativar, PecaChave);
    public event Action<SituacaoLicenca>? Mudou;

    public bool Autorizada => Situacao.Estado == EstadoLicenca.Autorizado;
    public string? Email => ClienteSite.Texto(_resposta?["license"]?["email"]);

    // ------------------------------------------------------------------ abertura

    /// <summary>
    /// Confere a licença salva. Dentro do prazo sem internet libera na hora e revalida no site em segundo plano;
    /// fora do prazo, só libera se o site confirmar. Também serve para "Tentar de novo".
    /// </summary>
    public async Task<SituacaoLicenca> RetomarAsync(bool revalidarEmFundo = true, CancellationToken ct = default)
    {
        await _trava.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var texto = _arquivo.Carregar();
            if (texto is null || Ler(texto) is not { } resposta) return Definir(EstadoLicenca.Ativar, PecaChave);
            if (Conferir(resposta) is { } erro)
            {
                _arquivo.Apagar();
                return Definir(EstadoLicenca.Ativar, erro, "LOCAL");
            }
            _resposta = resposta;
            if (DentroDoPrazo(resposta))
            {
                var st = Definir(EstadoLicenca.Autorizado, "Licença ativa.");
                if (revalidarEmFundo)
                {
                    _ = Task.Run(() => RevalidarAsync(CancellationToken.None));
                    return st;
                }
            }
        }
        finally { _trava.Release(); }
        return await RevalidarAsync(ct).ConfigureAwait(false);
    }

    public async Task<SituacaoLicenca> RevalidarAsync(CancellationToken ct = default)
    {
        await _trava.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_resposta is not { } resposta) return Situacao;
            var lic = resposta["license"]!;
            var email = ClienteSite.Texto(lic["email"]);
            var corpo = new Dictionary<string, object?>
            {
                ["license_id"] = ClienteSite.Texto(lic["license_id"]),
                ["activation_id"] = ClienteSite.Texto(lic["activation_id"]),
                ["software"] = ProdutoId,
                ["email"] = email,
                ["machine_id"] = _computador,
                ["software_version"] = Versao,
                ["system_info"] = Computador.Sistema(),
            };
            JsonObject nova;
            try { nova = await _site.RevalidarAsync(corpo, ct).ConfigureAwait(false); }
            catch (SemComunicacao)
            {
                return DentroDoPrazo(resposta)
                    ? Definir(EstadoLicenca.Autorizado, "Licença ativa (sem conferir no site agora).")
                    : Definir(EstadoLicenca.SemComunicacao,
                        $"Conecte-se à internet para confirmar a licença (fica liberada por até {Licenciamento.DiasOffline} dias sem internet).");
            }
            catch (Recusa e)
            {
                if (RecusasDefinitivas.Contains(e.Codigo))
                {
                    Esquecer();
                    return Definir(EstadoLicenca.Ativar, e.Message, e.Codigo);
                }
                return Definir(DentroDoPrazo(resposta) ? EstadoLicenca.Autorizado : EstadoLicenca.SemComunicacao, e.Message, e.Codigo);
            }
            if (Conferir(nova, email) is { } erro)
                return Definir(DentroDoPrazo(resposta) ? EstadoLicenca.Autorizado : EstadoLicenca.SemComunicacao, erro);
            _arquivo.Salvar(nova.ToJsonString());
            _resposta = nova;
            return Definir(EstadoLicenca.Autorizado, "Licença ativa.");
        }
        finally { _trava.Release(); }
    }

    /// <summary>Primeira ativação neste computador (precisa de internet).</summary>
    public async Task<SituacaoLicenca> AtivarAsync(string? email, string? chave, CancellationToken ct = default)
    {
        email = (email ?? "").Trim().ToLowerInvariant();
        chave = (chave ?? "").Trim().ToUpperInvariant();
        var arroba = email.IndexOf('@');
        if (arroba <= 0 || !email[(arroba + 1)..].Contains('.')) return Definir(EstadoLicenca.Ativar, "Informe um e-mail válido.", "EMAIL");
        if (chave.Length == 0) return Definir(EstadoLicenca.Ativar, "Informe a chave da licença.", "CHAVE");
        var corpo = new Dictionary<string, object?>
        {
            ["app_id"] = Licenciamento.AppId,
            ["software"] = ProdutoId,
            ["email"] = email,
            ["license_key"] = chave,
            ["machine_id"] = _computador,
            ["machine_name"] = Computador.Nome,
            ["software_version"] = Versao,
            ["system_info"] = Computador.Sistema(),
        };
        await _trava.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            JsonObject resposta;
            try { resposta = await _site.AtivarAsync(corpo, ct).ConfigureAwait(false); }
            catch (SemComunicacao) { return Definir(EstadoLicenca.Ativar, "Sem comunicação com o site. Verifique a internet e tente de novo.", "NETWORK"); }
            catch (Recusa e) { return Definir(EstadoLicenca.Ativar, e.Message, e.Codigo); }
            if (Conferir(resposta, email) is { } erro) return Definir(EstadoLicenca.Ativar, erro, "LOCAL");
            _arquivo.Salvar(resposta.ToJsonString());
            _resposta = resposta;
            return Definir(EstadoLicenca.Autorizado, "Licença ativada.");
        }
        finally { _trava.Release(); }
    }

    /// <summary>Esquece a licença neste computador (para usar outra chave). A ativação continua no site.</summary>
    public void Remover()
    {
        _trava.Wait();
        try { Esquecer(); Definir(EstadoLicenca.Ativar, PecaChave); }
        finally { _trava.Release(); }
    }

    // ------------------------------------------------------------------ regras

    /// <summary>Mensagem do problema, ou null se a resposta assinada vale para este produto e computador.</summary>
    private string? Conferir(JsonObject resposta, string? email = null)
    {
        if (resposta["ok"]?.GetValueKind() != JsonValueKind.True
            || !string.Equals(ClienteSite.Texto(resposta["status"]), "ACTIVE", StringComparison.OrdinalIgnoreCase)
            || resposta["license"] is not JsonObject lic || ClienteSite.Texto(resposta["signature"]) is not { } assinatura)
            return "Licença inválida. Ative de novo.";
        if (!Atualizacao.AssinaturaValida(lic, assinatura, _chavePublica)) return "Licença inválida ou corrompida. Ative de novo.";
        if (ClienteSite.Texto(lic["app_id"]) != Licenciamento.AppId || ClienteSite.Texto(lic["product_id"]) != ProdutoId)
            return "Esta licença é de outro programa.";
        if (ClienteSite.Texto(lic["machine_id"]) != _computador) return "A licença pertence a outro computador. Ative de novo.";
        if (email is not null && !string.Equals(ClienteSite.Texto(lic["email"]), email, StringComparison.OrdinalIgnoreCase))
            return "O e-mail não corresponde à licença.";
        if (lic["revoked"]?.GetValueKind() == JsonValueKind.True
            || string.Equals(ClienteSite.Texto(lic["status"]), "REVOKED", StringComparison.OrdinalIgnoreCase))
            return ClienteSite.Mensagens["LICENSE_REVOKED"];
        if (Data(lic["expires_at_utc"]) is { } vence && vence < _agora()) return ClienteSite.Mensagens["LICENSE_EXPIRED"];
        return null;
    }

    private bool DentroDoPrazo(JsonObject resposta)
    {
        if (resposta["license"] is not JsonObject lic) return false;
        if (lic["offline_allowed"]?.GetValueKind() == JsonValueKind.False) return false;
        var referencia = Data(lic["last_validation_utc"]) ?? Data(lic["last_server_validation_utc"]) ?? Data(lic["issued_at_utc"]);
        if (referencia is not { } r) return false;
        var dias = lic["offline_max_days"] is JsonValue v && v.GetValueKind() == JsonValueKind.Number && v.TryGetValue<int>(out var d)
            ? d : Licenciamento.DiasOffline;
        var agora = _agora();
        return r.AddDays(-1) <= agora && agora <= r.AddDays(Math.Max(0, dias));
    }

    private static DateTimeOffset? Data(JsonNode? no) =>
        ClienteSite.Texto(no) is { Length: > 0 } t
        && DateTimeOffset.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d)
            ? d : null;

    private static JsonObject? Ler(string texto)
    {
        try { return JsonNode.Parse(texto) as JsonObject; } catch (JsonException) { return null; }
    }

    private void Esquecer()
    {
        _arquivo.Apagar();
        _resposta = null;
    }

    private SituacaoLicenca Definir(EstadoLicenca estado, string mensagem, string? codigo = null)
    {
        var st = new SituacaoLicenca(estado, mensagem, codigo);
        Situacao = st;
        try { Mudou?.Invoke(st); } catch { /* falha de quem escuta não derruba a licença */ }
        return st;
    }
}
