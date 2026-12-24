using System.Globalization;
using System.Text;
using WhisperLoom.Core.Contracts;

namespace WhisperLoom.Core.Api;

/// <summary>
/// Prüft eine eingetippte Base-URL (Port von <c>api/ServerUrlCheck.kt</c>). Unverschlüsseltes http:// ist nur zu privaten
/// Adressen sinnvoll (LAN, VPN, Tailscale) — sonst ein Hinweis.
/// </summary>
public static class ServerUrlCheck
{
    public enum Severity
    {
        /// <summary>Zugang gilt als unvollständig.</summary>
        Error,

        /// <summary>Nur Hinweis.</summary>
        Warning,
    }

    public sealed record Problem(Severity Severity, string Message);

    public const string MsgInvalid = "Ungültige URL";
    public const string MsgScheme = "URL muss mit http:// oder https:// beginnen";
    public const string MsgNoHost = "Kein Host in der URL";
    public const string MsgHttpsRequired = "Dieser Anbieter braucht https://";
    public const string MsgPublicHttp = "Unverschlüsselt über das Internet — https:// oder VPN (Tailscale) verwenden";
    public const string MsgV1 = "Base-URL endet normalerweise auf /v1";

    private static readonly string[] PrivateSuffixes = [".local", ".lan", ".home.arpa", ".internal"];

    /// <summary>localhost, RFC 1918, Link-Local, Tailscale-CGNAT (100.64/10), IPv6-ULA/Loopback, mDNS-Endungen.</summary>
    public static bool IsPrivateHost(string host)
    {
        var h = host.Trim().ToLowerInvariant().TrimStart('[').TrimEnd(']');
        if (h.Length == 0) return false;
        if (h == "localhost" || PrivateSuffixes.Any(s => h.EndsWith(s, StringComparison.Ordinal))) return true;
        if (h.Contains(':', StringComparison.Ordinal))
        {
            return h == "::1" || h.StartsWith("fc", StringComparison.Ordinal) || h.StartsWith("fd", StringComparison.Ordinal) ||
                h.StartsWith("fe80:", StringComparison.Ordinal);
        }
        var parts = h.Split('.');
        if (parts.Length != 4) return false;
        var p = new int[4];
        for (var i = 0; i < 4; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out p[i]) || p[i] > 255) return false;
        }
        return p[0] == 10 || p[0] == 127 ||
            (p[0] == 172 && p[1] is >= 16 and <= 31) ||
            (p[0] == 192 && p[1] == 168) ||
            (p[0] == 169 && p[1] == 254) ||
            (p[0] == 100 && p[1] is >= 64 and <= 127);
    }

    /// <summary>
    /// Adresse für Vorschau, Ausgabe und Meldungen: Nutzer und Passwort werden zu <c>***</c>, Abfrage und Fragment zu <c>?***</c>.
    /// Schema, Host, Port und Pfad bleiben sichtbar, denn sie sagen, wohin Diktate gehen. Host und Port nennt <see cref="Uri"/>, also
    /// das wirkliche Ziel. Steht irgendwo hinter dem Host ein <c>@</c>, fällt auch der Pfad weg: In
    /// <c>https://nutzer:1234/geheim?x@host/v1</c> ist <c>nutzer</c> der Host und <c>geheim</c> ein Teil des Passworts. Von einem Text, der keine http(s)-Adresse ist, bleibt nur
    /// <c>***</c>. Alles in ASCII, denn die Liste gibt den Text als JSON aus.
    /// </summary>
    public static string WithoutCredentials(string baseUrl)
    {
        var text = baseUrl.Trim();
        if (text.Length == 0)
        {
            return baseUrl;
        }
        if (!AbsoluteUri.TryParse(text, out var u) || u.Scheme is not ("http" or "https"))
        {
            return "***";
        }
        var behindHost = u.PathAndQuery + u.Fragment;
        var hidesInPath = behindHost.Contains('@', StringComparison.Ordinal) || behindHost.Contains("%40", StringComparison.Ordinal);
        if (!hidesInPath && text.IndexOfAny(['@', '?', '#']) < 0)
        {
            return baseUrl;
        }
        var user = u.UserInfo.Length > 0 ? "***@" : "";
        var rest = u.Query.Length + u.Fragment.Length > 0 ? "?***" : "";
        return $"{u.Scheme}://{user}{u.Authority}{(hidesInPath ? "/***" : u.AbsolutePath)}{rest}";
    }

    /// <summary>
    /// Der Server, zu dem <paramref name="baseUrl"/> wirklich führt: Schema, Host und ein eigener Port. Ohne Nutzerteil
    /// (<c>https://api.openai.com@fremd.example</c> ist <c>fremd.example</c>), fremde Schriftzeichen als <c>xn--…</c>.
    /// "" = keine Adresse oder ein Name, den .NET nicht umwandelt (<c>https://_.beispiel</c> in fremder Schrift): Dorthin geht auch keine Anfrage.
    /// </summary>
    public static string ShownServer(string baseUrl)
    {
        try
        {
            if (!AbsoluteUri.TryCreate(baseUrl.Trim(), out var u) || u.Scheme is not ("http" or "https"))
            {
                return "";
            }
            var host = u.HostNameType == UriHostNameType.IPv6 ? $"[{u.IdnHost.Split('%')[0]}]" : u.IdnHost; // die Zone ist freier Text
            return !Ascii.IsValid(host) ? "" : $"{u.Scheme}://{host}{(u.IsDefaultPort ? "" : $":{u.Port}")}";
        }
        catch (UriFormatException)
        {
            return ""; // IdnHost wirft an manchen Namen
        }
    }

    /// <summary>null = in Ordnung. Der /v1-Hinweis gilt nur für den eigenen Server.</summary>
    public static Problem? Check(string baseUrl, ProviderInfo provider)
    {
        var trimmed = baseUrl.Trim();
        if (trimmed.Length == 0) return new Problem(Severity.Error, MsgInvalid);
        var sep = trimmed.IndexOf("://", StringComparison.Ordinal);
        var scheme = sep < 0 ? "" : trimmed[..sep].ToLowerInvariant();
        if (scheme is not ("http" or "https")) return new Problem(Severity.Error, MsgScheme);
        if (!AbsoluteUri.TryParse(trimmed, out var u)) return new Problem(Severity.Error, MsgInvalid);
        if (string.IsNullOrWhiteSpace(u.Host)) return new Problem(Severity.Error, MsgNoHost);
        if (scheme == "http")
        {
            if (!provider.AllowsHttp) return new Problem(Severity.Error, MsgHttpsRequired);
            if (!IsPrivateHost(u.Host)) return new Problem(Severity.Warning, MsgPublicHttp);
        }
        if (provider.IsCustom && !u.AbsolutePath.TrimEnd('/').EndsWith("/v1", StringComparison.Ordinal))
        {
            return new Problem(Severity.Warning, MsgV1);
        }
        return null;
    }

    /// <summary>
    /// Wie <see cref="Check"/> für ein Eingabefeld: Hier ist auch ein Name ohne DNS-Form (<c>https://server\uFF1A8000</c>) ein Fehler, denn
    /// jeder Aufruf dorthin scheitert.
    /// </summary>
    public static Problem? CheckInput(string baseUrl, ProviderInfo provider)
    {
        if (string.IsNullOrWhiteSpace(baseUrl)) return new Problem(Severity.Error, MsgScheme);
        var problem = Check(baseUrl, provider);
        return problem?.Severity == Severity.Error || AbsoluteUri.TryCreate(baseUrl.Trim(), out _) ? problem : new Problem(Severity.Error, MsgInvalid);
    }
}
