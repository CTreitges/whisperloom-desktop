using System.Net;

namespace WhisperLoom.Core.Api;

/// <summary>
/// Prüfung der eigenen Proxy-Adresse (<c>desktop.proxyUrl</c>, WL-PROXY). <see cref="Uri.TryCreate(string, UriKind, out Uri)"/>
/// allein reicht nicht: <c>C:\x</c>, <c>\\host\share</c> und <c>javascript:alert(1)</c> sind absolute URIs, aber
/// <see cref="WebProxy"/> wirft dafür <see cref="UriFormatException"/>.
/// </summary>
public static class ProxyAddress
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
    /// <c>http://proxy.firma.local:3128</c>. null = nicht nutzbar.
    /// </summary>
    public static Uri? Target(string? address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out _) || IsPathOrTypo(address))
        {
            return null;
        }
        try
        {
            return new WebProxy(address).Address is { Host.Length: > 0 } uri && Schemes.Contains(uri.Scheme) ? uri : null;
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
    /// Adresse für Meldungen und Änderungslisten: Nutzer und Passwort werden zu <c>***</c>. Arbeitet auf dem Text, weil auch
    /// Adressen erscheinen, die keine gültige URL sind (Passwort mit <c>/</c> oder <c>@</c>). Im Zweifel fällt mehr weg.
    /// </summary>
    public static string WithoutCredentials(string address)
    {
        var at = address.LastIndexOf('@');
        if (at < 0)
        {
            return address;
        }
        // Nur ein bekanntes Schema bleibt stehen: In „nutzer://geheim@proxy“ ist der Teil davor der Nutzer.
        var scheme = Schemes.FirstOrDefault(s => address.StartsWith(s + "://", StringComparison.OrdinalIgnoreCase)) is { } known ? known.Length + 3 : 0;
        return $"{address[..scheme]}***{address[at..]}";
    }
}
