// Portado de FbRecovery.Licensing (cliente do servidor NPAPcore), generalizado para qualquer programa Nexotool.
using System.IO;
namespace MarcaUi.Licenca;

public enum GuardState
{
    /// <summary>Precisa entrar pelo navegador.</summary>
    NeedsLogin,
    /// <summary>Conectado, sessão aberta e sinal de vida em dia.</summary>
    Authorized,
    /// <summary>Sem comunicação. Continua liberado até o fim da autorização (no máximo 10 min); tenta reconectar sozinho.</summary>
    Offline,
    /// <summary>A conta já está em uso em outro computador ou programa.</summary>
    Conflict,
    /// <summary>Sem licença, licença revogada, computador bloqueado ou limite de computadores.</summary>
    Denied,
}

public sealed record GuardStatus(GuardState State, string Message, string? Code = null, ConflictInfo? Conflict = null);

/// <summary>
/// Mantém o programa autorizado pelo servidor NPAPcore: login pelo navegador, sessão única, sinal de vida
/// (heartbeat) e renovação do acesso. Regras do documento de arquitetura:
/// <list type="bullet">
/// <item>sem servidor na abertura = sem acesso (não há modo offline);</item>
/// <item>acesso renovado a cada <c>refresh_in</c> (5 min); vale <c>expires_in</c> (10 min) e nunca é prolongado localmente;</item>
/// <item>sem comunicação: o programa continua liberado só até o acesso vencer; depois bloqueia e segue tentando reconectar.</item>
/// </list>
/// Os eventos <see cref="StatusChanged"/> chegam de outra thread (a interface precisa usar BeginInvoke).
/// </summary>
public sealed class LicenseGuard : IAsyncDisposable
{
    private static readonly TimeSpan ExpiryMargin = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    private readonly NpapClient _api;
    private readonly string _programa;
    private readonly ITokenStore _store;
    private readonly DeviceIdentity _device;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private string? _access;
    private DateTimeOffset _accessExpires = DateTimeOffset.MinValue;
    private DateTimeOffset _nextRefresh = DateTimeOffset.MinValue;
    private SessionInfo? _session;
    private CancellationTokenSource? _loopCts;
    private Task? _loop;

    public LicenseGuard(NpapClient api, ITokenStore store, DeviceIdentity device, string programa, TimeProvider? time = null)
    {
        _programa = programa; _api = api; _store = store; _device = device; _time = time ?? TimeProvider.System;
    }

    public GuardStatus Status { get; private set; } = new(GuardState.NeedsLogin, "Entre com sua conta.");
    public event Action<GuardStatus>? StatusChanged;
    public Uri Server => _api.BaseAddress;
    public DeviceIdentity Device => _device;

    private DateTimeOffset Now => _time.GetUtcNow();

    /// <summary>Pode executar operações protegidas agora? (sessão aberta e acesso dentro da validade)</summary>
    public bool IsAuthorized => Status.State is GuardState.Authorized or GuardState.Offline
                                && _session is not null && Now < _accessExpires;

    /// <summary>Quanto tempo ainda resta de autorização (só faz sentido sem comunicação).</summary>
    public TimeSpan AuthorizedFor => _session is null ? TimeSpan.Zero : (_accessExpires - Now) is var t && t > TimeSpan.Zero ? t : TimeSpan.Zero;

    /// <summary>
    /// Acesso atual para os trabalhos no servidor (o token gira sozinho; peça de novo a cada chamada).
    /// Null quando não há sessão autorizada.
    /// </summary>
    public (string AccessToken, Guid SessionId)? CurrentAccess =>
        IsAuthorized && _access is { } a && _session is { } s ? (a, s.SessionId) : null;

    // ------------------------------------------------------------------ entrada

    /// <summary>Tenta entrar sozinho com o acesso salvo da última vez. Também serve para "Tentar de novo".</summary>
    public async Task<GuardStatus> ResumeAsync(CancellationToken ct = default)
    {
        await StopLoopAsync().ConfigureAwait(false);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var refresh = _store.Load();
            if (refresh is null) return Set(GuardState.NeedsLogin, "Entre com sua conta pelo navegador.");
            try
            {
                Accept(await _api.RefreshAsync(refresh, _device.Id, ct).ConfigureAwait(false));
            }
            catch (NpapException e) when (e.IsNetwork)
            {
                return Set(GuardState.Offline, "Sem comunicação com o servidor. Verifique a internet e tente de novo.", e.Code);
            }
            catch (NpapException e) { return AuthFailure(e); }
            return await OpenSessionAndStartAsync(ct).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    /// <summary>Passo 1 do login: pede o código que a pessoa confirma no site.</summary>
    public Task<DeviceCodeInfo> BeginLoginAsync(CancellationToken ct = default) =>
        _api.RequestDeviceCodeAsync(_device.Id, _device.Label, ct);

    /// <summary>Passo 2 do login: aguarda a confirmação no site e abre a sessão.</summary>
    public async Task<GuardStatus> CompleteLoginAsync(DeviceCodeInfo code, CancellationToken ct = default)
    {
        await StopLoopAsync().ConfigureAwait(false);
        var interval = TimeSpan.FromSeconds(Math.Max(1, code.Interval));
        var deadline = Now.AddSeconds(code.ExpiresIn);
        while (Now < deadline)
        {
            await Task.Delay(interval, _time, ct).ConfigureAwait(false);
            TokenSet tokens;
            try
            {
                tokens = await _api.PollTokenAsync(code.DeviceCode, _device.Id, ct).ConfigureAwait(false);
            }
            catch (NpapException e)
            {
                switch (e.Code)
                {
                    case "AUTHORIZATION_PENDING": case "NETWORK": continue;
                    case "SLOW_DOWN": interval += TimeSpan.FromSeconds(5); continue;
                    case "EXPIRED_TOKEN": case "INVALID_DEVICE_CODE":
                        return Set(GuardState.NeedsLogin, "O código expirou. Clique em Entrar pelo navegador de novo.", e.Code);
                    case "ACCESS_DENIED":
                        return Set(GuardState.NeedsLogin, "O login foi recusado no site.", e.Code);
                    default:
                        return AuthFailure(e);
                }
            }
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                Accept(tokens);
                return await OpenSessionAndStartAsync(ct).ConfigureAwait(false);
            }
            finally { _gate.Release(); }
        }
        return Set(GuardState.NeedsLogin, "O código expirou. Clique em Entrar pelo navegador de novo.", "EXPIRED_TOKEN");
    }

    // ------------------------------------------------------------------ saída

    /// <summary>Sair da conta neste computador: revoga o acesso no servidor e apaga o acesso salvo.</summary>
    public async Task LogoutAsync()
    {
        await StopLoopAsync().ConfigureAwait(false);
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_access is not null)
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                try { await _api.LogoutAsync(_access, cts.Token).ConfigureAwait(false); } catch { /* sem rede: o acesso vence sozinho */ }
            }
            _store.Clear();
            Forget();
            Set(GuardState.NeedsLogin, "Você saiu da conta.");
        }
        finally { _gate.Release(); }
    }

    /// <summary>Fechar o programa: encerra a sessão no servidor (libera a conta) e mantém o acesso salvo para a próxima abertura.</summary>
    public async Task CloseAsync()
    {
        await StopLoopAsync().ConfigureAwait(false);
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_access is not null && _session is { } s)
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                try { await _api.CloseSessionAsync(_access, s.SessionId, s.Generation, cts.Token).ConfigureAwait(false); } catch { }
            }
            _session = null;
        }
        finally { _gate.Release(); }
    }

    public async ValueTask DisposeAsync() => await CloseAsync().ConfigureAwait(false);

    // ------------------------------------------------------------------ ciclo

    private void Accept(TokenSet t)
    {
        _access = t.AccessToken;
        _store.Save(t.RefreshToken);
        var now = Now;
        _accessExpires = now.AddSeconds(t.ExpiresIn) - ExpiryMargin;
        _nextRefresh = now.AddSeconds(Math.Max(5, t.RefreshIn));
    }

    private void Forget()
    {
        _access = null; _session = null;
        _accessExpires = DateTimeOffset.MinValue; _nextRefresh = DateTimeOffset.MinValue;
    }

    /// <summary>Abre (ou retoma) a sessão única. Chamar com o _gate tomado.</summary>
    private async Task<GuardStatus> OpenSessionAndStartAsync(CancellationToken ct)
    {
        var st = await TryOpenSessionAsync(ct).ConfigureAwait(false);
        if (st.State is GuardState.Authorized or GuardState.Offline) StartLoop();
        return st;
    }

    private async Task<GuardStatus> TryOpenSessionAsync(CancellationToken ct)
    {
        try
        {
            _session = await _api.OpenSessionAsync(_access!, ct).ConfigureAwait(false);
            return Set(GuardState.Authorized, "Conectado. Licença ativa.");
        }
        catch (NpapException e) when (e.Code == "SESSION_ALREADY_ACTIVE")
        {
            _session = null;
            var c = _api.LastConflict;
            var where = c?.DeviceLabel is { Length: > 0 } d ? $" no computador {d}" : "";
            var since = c is null ? "" : $" desde {c.Since.ToLocalTime():dd/MM HH:mm}";
            return Set(GuardState.Conflict,
                $"Sua conta já está em uso{where}{since}. Feche o programa lá (ou aguarde até 30 min se ele travou) e tente de novo.",
                e.Code, c);
        }
        catch (NpapException e) when (e.IsNetwork)
        {
            _session = null;
            return Set(GuardState.Offline, "Sem comunicação com o servidor. Tentando reconectar…", e.Code);
        }
        catch (NpapException e) { return AuthFailure(e); }
    }

    private void StartLoop()
    {
        _loopCts = new CancellationTokenSource();
        var ct = _loopCts.Token;
        _loop = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                var wait = _session is { } s && Status.State == GuardState.Authorized
                    ? TimeSpan.FromSeconds(Math.Max(1, s.HeartbeatInterval)) : RetryDelay;
                try { await Task.Delay(wait, _time, ct).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
                await _gate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    if (!await TickAsync(ct).ConfigureAwait(false)) return;   // estado final: para o ciclo
                }
                catch (OperationCanceledException) { return; }
                catch (Exception e) { Set(GuardState.Offline, "Falha inesperada: " + e.Message, "CLIENT_ERROR"); }
                finally { _gate.Release(); }
            }
        }, CancellationToken.None);
    }

    private async Task StopLoopAsync()
    {
        var cts = _loopCts; var loop = _loop;
        _loopCts = null; _loop = null;
        if (cts is null) return;
        cts.Cancel();
        try { if (loop is not null) await loop.ConfigureAwait(false); } catch { }
        cts.Dispose();
    }

    /// <summary>Uma volta do ciclo. Devolve false quando chegou a um estado que exige ação da pessoa.</summary>
    private async Task<bool> TickAsync(CancellationToken ct)
    {
        // 1) renovação do acesso (também quando venceu sem comunicação)
        if (Now >= _nextRefresh || Now >= _accessExpires)
        {
            var refresh = _store.Load();
            if (refresh is null) { Forget(); Set(GuardState.NeedsLogin, "Entre com sua conta pelo navegador."); return false; }
            try { Accept(await _api.RefreshAsync(refresh, _device.Id, ct).ConfigureAwait(false)); }
            catch (NpapException e) when (e.IsNetwork) { SetOffline(); return true; }
            catch (NpapException e) { AuthFailure(e); return false; }
        }

        // 2) sessão: abre/retoma se preciso, senão manda o sinal de vida
        if (_session is null)
        {
            var st = await TryOpenSessionAsync(ct).ConfigureAwait(false);
            if (st.State == GuardState.Offline) SetOffline();
            return st.State is GuardState.Authorized or GuardState.Offline;
        }
        try
        {
            await _api.HeartbeatAsync(_access!, _session.SessionId, _session.Generation, ct).ConfigureAwait(false);
            if (Status.State != GuardState.Authorized) Set(GuardState.Authorized, "Conectado. Licença ativa.");
            return true;
        }
        catch (NpapException e) when (e.IsNetwork) { SetOffline(); return true; }
        catch (NpapException e) when (e.Code is "STALE_GENERATION" or "SESSION_CLOSED" or "NO_SESSION" or "SESSION_BUSY")
        {
            _session = null;   // a próxima volta reabre (retoma a mesma sessão se ela ainda estiver reservada)
            return true;
        }
        catch (NpapException e) when (e.Code == "UNAUTHORIZED")
        {
            _nextRefresh = DateTimeOffset.MinValue;   // acesso venceu: renova na próxima volta
            return true;
        }
        catch (NpapException e) { AuthFailure(e); return false; }
    }

    private void SetOffline()
    {
        var left = AuthorizedFor;
        Set(GuardState.Offline, left > TimeSpan.Zero
            ? $"Sem comunicação com o servidor. Liberado por mais {Math.Ceiling(left.TotalMinutes):0} min; tentando reconectar…"
            : "Sem comunicação com o servidor. Operações bloqueadas até reconectar…", "NETWORK");
    }

    private GuardStatus AuthFailure(NpapException e)
    {
        switch (e.Code)
        {
            case "NO_LICENSE": case "LICENSE_INVALID":
                _store.Clear(); Forget();
                return Set(GuardState.Denied, $"Esta conta não tem licença ativa do {_programa}.", e.Code);
            case "DEVICE_LIMIT_REACHED":
                _store.Clear(); Forget();
                return Set(GuardState.Denied, "A licença já está no limite de computadores. Fale com o suporte para liberar um computador.", e.Code);
            case "DEVICE_REVOKED":
                _store.Clear(); Forget();
                return Set(GuardState.Denied, "Este computador foi bloqueado para a sua conta.", e.Code);
            case "CLIENT_TOO_OLD":
                return Set(GuardState.Denied, e.Message, e.Code);
            case "REFRESH_TOKEN_REUSED":
                _store.Clear(); Forget();
                return Set(GuardState.NeedsLogin, "Acesso encerrado por segurança. Entre de novo pelo navegador.", e.Code);
            default:   // INVALID_REFRESH_TOKEN, TOKEN_REVOKED, UNAUTHORIZED, outros
                _store.Clear(); Forget();
                return Set(GuardState.NeedsLogin, "Sua sessão foi encerrada ou expirou. Entre de novo pelo navegador.", e.Code);
        }
    }

    private GuardStatus Set(GuardState state, string message, string? code = null, ConflictInfo? conflict = null)
    {
        var st = new GuardStatus(state, message, code, conflict);
        Status = st;
        try { StatusChanged?.Invoke(st); } catch { /* falha de quem escuta não derruba o ciclo */ }
        return st;
    }
}
