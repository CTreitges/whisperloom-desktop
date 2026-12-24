using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace WhisperLoom.App.Management;

/// <summary>Antwort von <c>POST /api/v1/enroll</c>. Das Token kommt nur einmal; <see cref="ToString"/> ohne Token.</summary>
public sealed record EnrollResult(string DeviceId, string DeviceToken, string State, string TenantName, int PollAfterSec)
{
    public override string ToString() => $"EnrollResult(deviceId={DeviceId}, state={State}, tenant={TenantName})";
}

/// <summary>Antwort von <c>GET /api/v1/device</c>.</summary>
public sealed record DeviceInfo(string DeviceId, string State, string TenantName, bool RotateToken, int PollAfterSec);

/// <summary>
/// Antwort von <c>GET /api/v1/config</c>: <see cref="NotModified"/> nur bei 304, sonst Körper und ETag. Ohne 304 heißt
/// <see cref="Body"/> null: keine lesbare Konfiguration (<see cref="ServerReply"/>), also ablehnen.
/// </summary>
public sealed record ConfigResponse(bool NotModified, string? ETag, JsonObject? Body);

/// <summary>Der Server antwortete mit Fehler (<c>docs/server-api.md</c> §1.2). <see cref="Error"/> = Code, z. B. <c>device_blocked</c>.</summary>
public sealed class ManagementException(int status, string error, string message) : Exception(message)
{
    public int Status { get; } = status;

    public string Error { get; } = error;

    /// <summary>Erfolgsstatus, aber ohne brauchbaren Inhalt (auch eine Seite, die vor dem Server antwortet).</summary>
    public bool IsUnusableReply => Status is >= 200 and <= 299;
}

/// <summary>Server nicht erreichbar (DNS, TLS, Zeitlimit): die App behält die letzte Konfiguration.</summary>
public sealed class ManagementOfflineException(Exception inner) : Exception("Firmen-Server nicht erreichbar", inner);

/// <summary>
/// Client der Server-API v1 (<c>docs/server-api.md</c>): Enrollment, Gerätezustand, Konfiguration mit ETag, Token-Rotation,
/// Abmelden. Ohne Zustand; Token und Adresse übergibt der Aufrufer. Meldungen nennen nie Token oder Code.
/// </summary>
public sealed class ManagementApi(HttpClient http, string platform, string appVersion)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    /// <summary>
    /// Fehlercodes des Vertrags (<c>docs/server-api.md</c> §1.2). Jeder andere Text wird zu <c>http_&lt;status&gt;</c>, denn der
    /// Code steht im Log, in <c>status --json</c> und in der Ausgabe von <c>join</c>.
    /// </summary>
    private static readonly HashSet<string> ContractErrors = new(StringComparer.Ordinal)
    {
        "invalid_request", "device_unknown", "code_invalid", "not_found", "device_pending", "device_blocked", "tenant_blocked",
        "leave_not_allowed", "budget_exhausted", "too_many_pending", "payload_too_large", "client_outdated", "rate_limited",
        "internal_error", "upstream_error", "service_unavailable", "upstream_timeout",
    };

    public string UserAgent => $"WhisperLoom/{appVersion} ({platform})";

    public async Task<EnrollResult> EnrollAsync(string serverUrl, string code, string deviceName, CancellationToken ct)
    {
        var body = new JsonObject { ["code"] = code, ["platform"] = platform, ["appVersion"] = Clip(appVersion, 20) };
        if (!string.IsNullOrWhiteSpace(deviceName))
        {
            body["deviceName"] = Clip(deviceName.Trim(), 64);
        }
        var (status, _, json) = await SendAsync(HttpMethod.Post, serverUrl, "/enroll", null, body, null, ct).ConfigureAwait(false);
        return new EnrollResult(Text(json, "deviceId"), Token(status, json), Required(status, json, "state"), Text(json, "tenantName"),
            Number(json, "pollAfterSec", 10));
    }

    public async Task<DeviceInfo> DeviceAsync(string serverUrl, string token, CancellationToken ct)
    {
        var (status, _, json) = await SendAsync(HttpMethod.Get, serverUrl, "/device", token, null, null, ct).ConfigureAwait(false);
        return new DeviceInfo(Text(json, "deviceId"), Required(status, json, "state"), Text(json, "tenantName"),
            json?["rotateToken"]?.GetValueKind() == System.Text.Json.JsonValueKind.True, Number(json, "pollAfterSec", 10));
    }

    public async Task<ConfigResponse> ConfigAsync(string serverUrl, string token, string? etag, CancellationToken ct)
    {
        var (status, headers, json) = await SendAsync(HttpMethod.Get, serverUrl, "/config", token, null, etag, ct).ConfigureAwait(false);
        return status == HttpStatusCode.NotModified
            ? new ConfigResponse(true, etag, null)
            : new ConfigResponse(false, headers?.ETag?.Tag, json is not null && ServerReply.IsConfig(json) ? json : null);
    }

    public async Task<string> RotateTokenAsync(string serverUrl, string token, CancellationToken ct)
    {
        var (status, _, json) = await SendAsync(HttpMethod.Post, serverUrl, "/device/token", token, new JsonObject(), null, ct).ConfigureAwait(false);
        return Token(status, json);
    }

    public Task LeaveAsync(string serverUrl, string token, CancellationToken ct) =>
        SendAsync(HttpMethod.Post, serverUrl, "/device/leave", token, new JsonObject(), null, ct);

    private async Task<(HttpStatusCode, HttpResponseHeaders?, JsonObject?)> SendAsync(HttpMethod method, string serverUrl, string route,
        string? token, JsonObject? body, string? etag, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, serverUrl.TrimEnd('/') + "/api/v1" + route);
        request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        if (etag is not null)
        {
            request.Headers.TryAddWithoutValidation("If-None-Match", etag);
        }
        if (body is not null)
        {
            request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        }
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timer.CancelAfter(Timeout);
        HttpResponseMessage response;
        byte[] reply;
        try
        {
            response = await http.SendAsync(request, timer.Token).ConfigureAwait(false);
            reply = await response.Content.ReadAsByteArrayAsync(timer.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException)
        {
            throw new ManagementOfflineException(e);
        }
        using (response)
        {
            var status = response.StatusCode;
            var json = ServerReply.Parse(reply) ?? ServerReply.BlockOnly((int)status, reply);
            if (status == HttpStatusCode.NotModified || ((int)status is >= 200 and <= 299))
            {
                return (status, response.Headers, json);
            }
            var error = Text(json, "error");
            throw new ManagementException((int)status, ContractErrors.Contains(error) ? error : $"http_{(int)status}",
                Clip(Text(json, "message"), 200));
        }
    }

    /// <summary>Pflichtfeld einer Erfolgsantwort. Fehlt es oder ist der Body unlesbar, gilt das als Serverfehler: nichts übernehmen.</summary>
    private static string Required(HttpStatusCode status, JsonObject? json, string name) =>
        Text(json, name) is { Length: > 0 } value ? value : throw Unusable(status, name);

    /// <summary>Geräte-Token; nur sichtbare ASCII-Zeichen, sonst scheiterte jede weitere Anfrage am Authorization-Header.</summary>
    private static string Token(HttpStatusCode status, JsonObject? json) =>
        Required(status, json, "deviceToken") is { Length: <= ServerReply.MaxKeyLength } token && token.All(c => c is > ' ' and <= '~')
            ? token : throw Unusable(status, "deviceToken");

    private static ManagementException Unusable(HttpStatusCode status, string name) =>
        new((int)status, "internal_error", $"Antwort ohne brauchbares Feld {name}");

    private static string Text(JsonObject? json, string name) =>
        json?[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";

    private static int Number(JsonObject? json, string name, int fallback) =>
        json?[name] is JsonValue v && v.TryGetValue<int>(out var n) && n > 0 ? n : fallback;

    private static string Clip(string value, int max) => value.Length <= max ? value : value[..max];
}
