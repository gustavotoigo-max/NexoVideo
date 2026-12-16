// Portado de FbRecovery.Licensing (cliente do servidor NPAPcore), generalizado para qualquer programa Nexotool.
using System.IO;
using System.Net.Http;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MarcaUi.Licenca;

/// <summary>Erro devolvido pelo servidor NPAPcore (ou falha de rede, com Code = "NETWORK").</summary>
public sealed class NpapException(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public bool IsNetwork => Code == "NETWORK";
}

public sealed record DeviceCodeInfo(string DeviceCode, string UserCode, string VerificationUri,
    string VerificationUriComplete, int ExpiresIn, int Interval);
public sealed record TokenSet(string AccessToken, string TokenType, int ExpiresIn, string RefreshToken, int RefreshIn);
public sealed record SessionInfo(Guid SessionId, long Generation, string State, string ProductId, bool Resumed,
    int HeartbeatInterval, int HeartbeatTimeout);
public sealed record ConflictInfo(string Code, string Message, string ProductId, string? DeviceLabel, DateTime Since);

/// <summary>Chamadas HTTP ao servidor NPAPcore (API v1). Sem estado: quem guarda tokens é o <see cref="LicenseGuard"/>.</summary>
public sealed class NpapClient : IDisposable
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly HttpClient _http;
    public Uri BaseAddress => _http.BaseAddress!;
    public string ProductId { get; }
    public string ClientVersion { get; }

    public NpapClient(Uri baseAddress, string productId, string clientVersion, HttpMessageHandler? handler = null)
    {
        _http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        _http.BaseAddress = baseAddress;
        _http.Timeout = TimeSpan.FromSeconds(20);
        _http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue(productId, clientVersion));
        ProductId = productId;
        ClientVersion = clientVersion;
    }

    public Task<DeviceCodeInfo> RequestDeviceCodeAsync(string deviceId, string? deviceLabel, CancellationToken ct) =>
        SendAsync<DeviceCodeInfo>(HttpMethod.Post, "api/v1/auth/device",
            new { product_id = ProductId, device_id = deviceId, device_label = deviceLabel, client_version = ClientVersion }, null, ct);

    public Task<TokenSet> PollTokenAsync(string deviceCode, string deviceId, CancellationToken ct) =>
        SendAsync<TokenSet>(HttpMethod.Post, "api/v1/auth/token", new { device_code = deviceCode, device_id = deviceId }, null, ct);

    public Task<TokenSet> RefreshAsync(string refreshToken, string deviceId, CancellationToken ct) =>
        SendAsync<TokenSet>(HttpMethod.Post, "api/v1/auth/refresh", new { refresh_token = refreshToken, device_id = deviceId }, null, ct);

    public Task LogoutAsync(string accessToken, CancellationToken ct) =>
        SendAsync<object>(HttpMethod.Post, "api/v1/auth/logout", null, accessToken, ct);

    /// <summary>Abre a sessão única. Em 409 lança <see cref="NpapException"/> com Code SESSION_ALREADY_ACTIVE e <see cref="LastConflict"/> preenchido.</summary>
    public Task<SessionInfo> OpenSessionAsync(string accessToken, CancellationToken ct) =>
        SendAsync<SessionInfo>(HttpMethod.Post, "api/v1/sessions", null, accessToken, ct);

    public Task HeartbeatAsync(string accessToken, Guid sessionId, long generation, CancellationToken ct) =>
        SendAsync<object>(HttpMethod.Post, $"api/v1/sessions/{sessionId}/heartbeat", new { generation }, accessToken, ct);

    public Task CloseSessionAsync(string accessToken, Guid sessionId, long generation, CancellationToken ct) =>
        SendAsync<object>(HttpMethod.Post, $"api/v1/sessions/{sessionId}/close", new { generation }, accessToken, ct);

    /// <summary>Detalhes do último 409 SESSION_ALREADY_ACTIVE (programa, computador e desde quando).</summary>
    public ConflictInfo? LastConflict { get; private set; }

    private async Task<T> SendAsync<T>(HttpMethod method, string path, object? body, string? accessToken, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(method, path);
        if (body is not null) req.Content = JsonContent.Create(body, options: Json);
        if (accessToken is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        HttpResponseMessage resp;
        try
        {
            resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException e) { throw new NpapException(0, "NETWORK", "Sem comunicação com o servidor: " + e.Message); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new NpapException(0, "NETWORK", "O servidor não respondeu a tempo.");
        }

        using (resp)
        {
            var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode)
            {
                if (resp.StatusCode == HttpStatusCode.NoContent || string.IsNullOrWhiteSpace(text) || typeof(T) == typeof(object))
                    return default!;
                return JsonSerializer.Deserialize<T>(text, Json) ?? throw new NpapException((int)resp.StatusCode, "BAD_RESPONSE", "Resposta vazia do servidor.");
            }

            string code = "HTTP_" + (int)resp.StatusCode, message = $"Erro {(int)resp.StatusCode} do servidor.";
            try
            {
                using var doc = JsonDocument.Parse(text);
                if (doc.RootElement.TryGetProperty("code", out var c)) code = c.GetString() ?? code;
                if (doc.RootElement.TryGetProperty("message", out var m)) message = m.GetString() ?? message;
                if (code == "SESSION_ALREADY_ACTIVE") LastConflict = JsonSerializer.Deserialize<ConflictInfo>(text, Json);
            }
            catch (JsonException) { /* corpo não-JSON (proxy, página de erro): fica o código HTTP */ }
            // servidor fora do ar ou com erro interno: é temporário, tratado como falta de comunicação
            if ((int)resp.StatusCode >= 500) code = "NETWORK";
            throw new NpapException((int)resp.StatusCode, code, message);
        }
    }

    public void Dispose() => _http.Dispose();
}
