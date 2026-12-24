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
        (IsUsable(address) && AbsoluteUri.TryCreate(address, out var u) && u.Scheme is "http" or "https" && u.Host.Length > 0);

    /// <summary>
    /// Kann der Handler die gespeicherte Adresse nutzen? Weiter als <see cref="IsValid"/>, damit schon laufende Formen
    /// (<c>proxy.firma.local:3128</c>, <c>socks5://…</c>) nach einem Update nicht still auf den System-Proxy wechseln.
    /// </summary>
    public static bool IsUsable(string? address) => Target(address) is not null;

    /// <summary>
    /// Adresse, die der Handler anspricht, ohne Nutzer und Passwort: Aus <c>proxy.firma.local:3128</c> macht <see cref="WebProxy"/>
    /// <c>http://proxy.firma.local:3128</c>. Handler, Vorschau und Key-Ziele nehmen alle diesen Wert, deshalb wirft der Handler an
    /// einer angenommenen Adresse nie (FIX-PROXYSTART). null = nicht nutzbar. Dazu gehört ein <c>@</c> hinter dem Host: In
    /// <c>http://nutzer:1234/geheim@proxy:3128</c> liest .NET <c>nutzer</c> als Host, in <c>http://fremd/@proxy.firma:3128</c>
    /// hält ein Leser den falschen Teil dafür (FIX-PROXYCRED B1, B7). Hat der Name keine DNS-Form
    /// (<c>fremd\uFF0Fproxy.firma</c>), wirft <see cref="Uri.IdnHost"/>; damit scheiterte sonst erst jeder Aufruf. Ebenso SOCKS
    /// ohne Port (C3 b): Ein Standard-Port fehlt dort, der Port wäre -1. Zur Zone einer IPv6-Adresse: <see cref="NormalizeZone"/>.
    /// </summary>
    public static Uri? Target(string? address)
    {
        try
        {
            if (!AbsoluteUri.TryCreate(address, out _) || IsPathOrTypo(address) || HasAtBehindCredentials(address, new WebProxy(address).Address!)
                || NormalizeZone(CutCredentials(address)) is not { } used)
            {
                return null;
            }
            return new WebProxy(used).Address is { IdnHost.Length: > 0, Port: >= 0 } uri && Schemes.Contains(uri.Scheme) ? uri : null;
        }
        catch (UriFormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// Ohne <c>://</c> stellt <see cref="WebProxy"/> selbst <c>http://</c> voran: Aus dem Windows-Pfad <c>C:/x</c> würde der Proxy
    /// <c>http://c/x</c>, aus dem Tippfehler <c>htp:/proxy:3128</c> der Host <c>htp</c>. Steht irgendwo ein <c>://</c>, muss die
    /// Adresse mit einem bekannten Schema beginnen, sonst schnitte <see cref="CutCredentials"/> es bei <c>http:\\x@https://proxy</c> mit weg.
    /// </summary>
    private static bool IsPathOrTypo(string address)
    {
        var colon = address.IndexOf(':', StringComparison.Ordinal);
        return address.Contains("://", StringComparison.Ordinal)
            ? KnownScheme(address).Length == 0
            : colon >= 0 && address[(colon + 1)..] is ['/' or '\\', ..];
    }

    /// <summary>Schema am Anfang samt <c>://</c>, so geschrieben wie in der Adresse; leer = keines oder ein unbekanntes.</summary>
    private static string KnownScheme(string address)
    {
        var text = address.TrimStart();
        return Schemes.FirstOrDefault(s => text.StartsWith(s + "://", StringComparison.OrdinalIgnoreCase)) is { } known ? text[..(known.Length + 3)] : "";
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
    /// Die Adresse ohne das, was vor dem einzigen <c>@</c> steht (<see cref="HasAtBehindCredentials"/>). Aus dem Text geschnitten,
    /// denn <see cref="UriBuilder"/> verliert die Zone einer IPv6-Adresse und wirft bei <c>http://x@\u202E.a:3128</c>: .NET entfernt
    /// das Richtungszeichen, und <c>.a</c> liest er nicht mehr.
    /// </summary>
    private static string CutCredentials(string address)
    {
        var at = address.IndexOf('@', StringComparison.Ordinal);
        var scheme = address.IndexOf("://", StringComparison.Ordinal);
        var start = scheme >= 0 && scheme < at ? scheme + 3 : 0;
        return at < 0 ? address : address.Remove(start, at + 1 - start);
    }

    /// <summary>
    /// Die Zone einer IPv6-Adresse so, wie der Verbindungsaufbau sie versteht; null = keine Zone, sondern beliebiger Text. .NET reicht sie
    /// ungeprüft durch: <c>%25eth0</c> (Schreibweise in Adressen) bleibt kodiert, und unter Windows scheitert damit jeder Aufruf.
    /// Gebraucht wird sie nur bei Link-Local-Adressen (<c>fe80::…</c>); an <c>[::1%1]</c> scheitert Windows ebenfalls, dort fällt sie weg.
    /// Erlaubt sind Nummern und Namen wie <c>5</c>, <c>eth0</c>, <c>br-lan</c>, <c>eth0.100</c>: In <c>[fe80::1%25proxy.firma]</c> oder
    /// <c>[fe80::1%2510.0.0.5]</c> hielte ein Leser die Zone für den Proxy. Eine Präfixlänge (<c>/64</c>) neben der Zone zählt ebenso wenig. <c>%25</c> ohne etwas dahinter ist die Schnittstelle 25.
    /// </summary>
    // Doku: https://www.rfc-editor.org/rfc/rfc6874#section-2 (Zone in Adressen, nur bei Link-Local; „%“ als „%25“)
    private static string? NormalizeZone(string address)
    {
        if (ZoneInHost().Match(address) is not { Success: true } match)
        {
            return address;
        }
        var zone = match.Groups["zone"].Value;
        zone = zone.Length > 2 && zone.StartsWith("25", StringComparison.Ordinal) ? zone[2..] : zone;
        if (!ZoneName().IsMatch(zone) || !IPAddress.TryParse(match.Groups["ip"].ValueSpan, out var ip))
        {
            return null;
        }
        return $"{match.Groups["before"].Value}{match.Groups["ip"].Value}{(ip.IsIPv6LinkLocal ? "%" + zone : "")}]{address[match.Length..]}";
    }

    [GeneratedRegex(@"^(?<before>\s*(?:[A-Za-z0-9]+://)?\[)(?<ip>[^\]%]*)%(?<zone>[^\]]*)\]")]
    private static partial Regex ZoneInHost();

    [GeneratedRegex(@"^(?:[0-9]+|(?=[0-9_-]*[A-Za-z])[A-Za-z0-9_-]+(?:\.[0-9]+){0,2})\z")]
    private static partial Regex ZoneName();

    /// <summary>
    /// Adresse für Meldungen und Änderungslisten: Nutzer und Passwort werden zu <c>***</c>. Host und Port kommen aus
    /// <see cref="Target"/>, nicht aus dem Text. Dahinter steht höchstens <c>/...</c>, denn der Rest kann ein Passwort sein
    /// (<c>http://nutzer:1234/geheim%40proxy:3128</c>) oder wie der Proxy aussehen (<c>http://[2001:db8::1]proxy:3128</c>). In einer
    /// nicht nutzbaren Adresse ist offen, was davon Host und was Passwort ist: Dann bleibt nur <c>***</c>. Alles in ASCII, denn die
    /// Liste gibt den Text als JSON aus und machte aus „…“ ein <c>\u2026</c>.
    /// </summary>
    public static string WithoutCredentials(string address)
    {
        if (address.Length == 0)
        {
            return address;
        }
        // Nur ein bekanntes Schema bleibt stehen: In „nutzer://geheim@proxy“ ist der Teil davor der Nutzer.
        var scheme = KnownScheme(address);
        if (Target(address) is not { } uri)
        {
            return scheme + "***";
        }
        var rest = uri.PathAndQuery + uri.Fragment is not ("" or "/") ? "/..." : address.TrimEnd().EndsWith('/') ? "/" : "";
        return $"{scheme}{(address.Contains('@', StringComparison.Ordinal) ? "***@" : "")}{HostAndPort(uri)}{rest}";
    }

    /// <summary>
    /// Wie <see cref="Uri.Authority"/>, dazu die Zone einer IPv6-Adresse und der Standard-Port: Bei <c>http://[2001:db8::1]3128</c> ist
    /// 80 der benutzte.
    /// </summary>
    private static string HostAndPort(Uri uri)
    {
        // Eine Zone, die selbst mit 25 beginnt, stünde sonst da wie eine kodierte (NormalizeZone).
        var host = uri.HostNameType == UriHostNameType.IPv6 ? $"[{uri.IdnHost.Replace("%25", "%2525", StringComparison.Ordinal)}]" : uri.Host;
        return $"{host}:{uri.Port}";
    }

    /// <summary>
    /// Fremder Meldungstext ohne Zugangsdaten: .NET nennt bei einem abgelehnten Tunnel (HTTP 407) die ganze Proxy-Adresse, auch die
    /// aus <c>HTTPS_PROXY</c>. Alles zwischen dem ersten <c>://</c> und dem letzten <c>@</c> fällt weg, denn das Passwort steht dort
    /// zum Teil entschlüsselt. Hinter Host und Port bleibt <c>/...</c> wie in <see cref="WithoutCredentials"/>: Bei
    /// <c>http://nutzer:1234/geheim%40proxy:3128</c> steht das Passwort dort. Es kann ein <c>'</c> enthalten, deshalb zählt das letzte
    /// <c>' failed</c>.
    /// </summary>
    // Doku: github.com/dotnet/runtime v10.0.0, System.Net.Http/src/Resources/Strings.resx, net_http_proxy_tunnel_returned_failure_status_code (abgerufen 2026-12-23)
    public static string HideCredentials(string message) =>
        RestOfProxyInText().Replace(CredentialsInText().Replace(message, "://***@"), "$1/...", 1);

    [GeneratedRegex("://.*@", RegexOptions.Singleline)]
    private static partial Regex CredentialsInText();

    /// <summary>Alles hinter Host und Port der Proxy-Adresse; ein einzelnes <c>/</c> bleibt stehen.</summary>
    [GeneratedRegex(@"(://[^/?#\\]*)(?:/.+|[?#\\].*)(?=' failed)", RegexOptions.Singleline)]
    private static partial Regex RestOfProxyInText();
}
