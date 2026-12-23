using System.Net;
using System.Text.RegularExpressions;

namespace WhisperLoom.Core.Api;

/// <summary>
/// Prüfung der eigenen Proxy-Adresse (<c>desktop.proxyUrl</c>, WL-PROXY). <see cref="Uri.TryCreate(string, UriKind, out Uri)"/>
/// allein reicht nicht: <c>C:\x</c>, <c>\\host\share</c> und <c>javascript:alert(1)</c> sind absolute URIs, aber
/// <see cref="WebProxy"/> wirft dafür <see cref="UriFormatException"/>.
/// </summary>
public static partial class ProxyAddress
{
    /// <summary>Schemas, die der Handler für Proxys kennt; andere wirft erst der Aufruf ab (<see cref="NotSupportedException"/>).</summary>
    // Doku: github.com/dotnet/runtime v10.0.0, System.Net.Http/src/Resources/Strings.resx, net_http_invalid_proxy_scheme (abgerufen 2026-12-23)
    private static readonly string[] Schemes = ["http", "https", "socks4", "socks4a", "socks5"];

    /// <summary>Regel für neue Werte (Einstellungsfenster, Import, Provisioning, Abgleich): leer oder http(s)-Adresse mit Host.</summary>
    public static bool IsValid(string address) =>
        address.Length == 0 ||
        (Uri.TryCreate(address, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && u.Host.Length > 0 && IsUsable(address));

    /// <summary>
    /// Kann der Handler die gespeicherte Adresse nutzen? Weiter als <see cref="IsValid"/>, damit schon laufende Formen
    /// (<c>proxy.firma.local:3128</c>, <c>socks5://…</c>) nach einem Update nicht still auf den System-Proxy wechseln.
    /// </summary>
    public static bool IsUsable(string? address) => Target(address) is not null;

    /// <summary>
    /// Adresse, die der Handler anspricht: Aus <c>proxy.firma.local:3128</c> macht <see cref="WebProxy"/>
    /// <c>http://proxy.firma.local:3128</c>. null = nicht nutzbar. Dazu gehört ein <c>@</c> hinter dem Host: In
    /// <c>http://nutzer:1234/geheim@proxy:3128</c> liest .NET <c>nutzer</c> als Host, in <c>http://fremd/@proxy.firma:3128</c>
    /// hält ein Leser den falschen Teil dafür (FIX-PROXYCRED B1, B7). Hat der Name keine DNS-Form
    /// (<c>fremd\uFF0Fproxy.firma</c>), wirft <see cref="Uri.IdnHost"/>; damit scheiterte sonst erst jeder Aufruf.
    /// </summary>
    public static Uri? Target(string? address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out _) || IsPathOrTypo(address))
        {
            return null;
        }
        try
        {
            return new WebProxy(address).Address is { IdnHost.Length: > 0 } uri && Schemes.Contains(uri.Scheme) && !HasAtBehindCredentials(address, uri) ? uri : null;
        }
        catch (UriFormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// Ohne <c>://</c> stellt <see cref="WebProxy"/> selbst <c>http://</c> voran: Aus dem Windows-Pfad <c>C:/x</c> würde der Proxy
    /// <c>http://c/x</c>, aus dem Tippfehler <c>htp:/proxy:3128</c> der Host <c>htp</c>.
    /// </summary>
    private static bool IsPathOrTypo(string address)
    {
        var colon = address.IndexOf(':', StringComparison.Ordinal);
        return !address.Contains("://", StringComparison.Ordinal) && colon >= 0 && address[(colon + 1)..] is ['/' or '\\', ..];
    }

    /// <summary>
    /// Ein <c>@</c>, das nicht Zugangsdaten und Host trennt. Gezählt wird im Text, denn die Teile der <see cref="Uri"/> sind nicht
    /// vollständig: Aus <c>http://x@[::1%25@proxy.firma]:3128</c> lässt <see cref="Uri.Host"/> die Zone weg, aus
    /// <c>http://x@[::1/64%25@proxy.firma]:3128</c> auch <see cref="Uri.IdnHost"/> (FIX-PROXYZONE). Leere Zugangsdaten
    /// (<c>http://@proxy:3128</c>) stehen nicht in <see cref="Uri.UserInfo"/>, ihr <c>@</c> folgt direkt auf das Schema.
    /// </summary>
    // Doku: https://learn.microsoft.com/dotnet/api/system.uri.host und …/system.uri.idnhost (abgerufen 2026-12-23)
    private static bool HasAtBehindCredentials(string address, Uri uri)
    {
        var credentials = uri.UserInfo.Length > 0 || address.Split("://", 2)[^1] is ['@', ..];
        return address.Count(c => c == '@') > (credentials ? 1 : 0);
    }

    /// <summary>
    /// Adresse für Meldungen und Änderungslisten: Nutzer und Passwort werden zu <c>***</c>. In einer nutzbaren Adresse
    /// (<see cref="Target"/>) trennt das letzte <c>@</c> die Zugangsdaten vom Host. In jeder anderen ist offen, was davon Host und
    /// was Passwort ist, auch ohne <c>@</c> (<c>http://nutzer:geheim%40proxy:3128</c>): Dann bleibt nur <c>***</c>.
    /// </summary>
    public static string WithoutCredentials(string address)
    {
        var usable = IsUsable(address);
        var at = address.LastIndexOf('@');
        if (address.Length == 0 || (usable && at < 0))
        {
            return address;
        }
        // Nur ein bekanntes Schema bleibt stehen: In „nutzer://geheim@proxy“ ist der Teil davor der Nutzer.
        var scheme = Schemes.FirstOrDefault(s => address.StartsWith(s + "://", StringComparison.OrdinalIgnoreCase)) is { } known ? known.Length + 3 : 0;
        return $"{address[..scheme]}***{(usable ? address[at..] : "")}";
    }

    /// <summary>
    /// Fremder Meldungstext ohne Zugangsdaten: .NET nennt bei einem abgelehnten Tunnel (HTTP 407) die ganze Proxy-Adresse, auch die
    /// aus <c>HTTPS_PROXY</c>. Alles zwischen dem ersten <c>://</c> und dem letzten <c>@</c> fällt weg, denn das Passwort steht dort
    /// zum Teil entschlüsselt.
    /// </summary>
    // Doku: github.com/dotnet/runtime v10.0.0, System.Net.Http/src/Resources/Strings.resx, net_http_proxy_tunnel_returned_failure_status_code (abgerufen 2026-12-23)
    public static string HideCredentials(string message) => CredentialsInText().Replace(message, "://***@");

    [GeneratedRegex("://.*@", RegexOptions.Singleline)]
    private static partial Regex CredentialsInText();
}
