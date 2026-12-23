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
    public static bool IsUsable(string? address)
    {
        // Ohne "://" stellt WebProxy selbst http:// voran: Aus dem Windows-Pfad C:/x würde sonst der Proxy http://c/x.
        if (!Uri.TryCreate(address, UriKind.Absolute, out _) || address.TrimStart() is [_, ':', '/' or '\\', ..])
        {
            return false;
        }
        try
        {
            return new WebProxy(address).Address is { Host.Length: > 0 } uri && Schemes.Contains(uri.Scheme);
        }
        catch (UriFormatException)
        {
            return false;
        }
    }
}
