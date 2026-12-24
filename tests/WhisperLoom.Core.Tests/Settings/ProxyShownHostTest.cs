using System.Net;
using System.Text.Json;
using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.Core.Tests.Settings;

/// <summary>
/// FIX-PROXYCRED B1/B7: Die Änderungsliste (Vorschau im Fenster, <c>import</c>) nennt nur den Proxy, den die App anspricht. Ein
/// <c>@</c> hinter dem Host ließ sie vorher den Teil danach zeigen: <c>http://fremd.example:8080/@proxy.firma.example:3128</c>
/// erschien als <c>***@proxy.firma.example:3128</c>, benutzt wurde <c>fremd.example</c>.
/// </summary>
public class ProxyShownHostTest
{
    private const string Other = "http://anderer.example:8080";

    /// <summary>Echte Zugangsdaten, auch mit prozentkodiertem <c>@</c>, <c>/</c>, <c>?</c> und <c>#</c>, und <c>%40</c> im Pfad.</summary>
    public static TheoryData<string> Usable =>
    [
        "http://nutzer:passwort@proxy.firma:3128",
        "http://nutzer:passwort@proxy.firma:3128/",
        "http://nutzer:ge%40heim@proxy.firma.example:3128",
        "http://nutzer:ge%2Fhe%3Fim%23@proxy.firma.example:3128",
        "http://nutzer%40firma.example:geheim@proxy.firma.example:3128",
        "http://proxy.firma.example:3128@fremd.example:8080",
        "http://nutzer:geheim@fremd.example:8080/%40proxy.firma.example:3128",
        "http://fremd.example:8080/%40proxy.firma.example:3128",
        "https://nutzer:geheim@proxy.firma.example",
        "http://nutzer:geheim@[::1]:3128",
        "http://[::1]:3128",
        "http://[fe80::1%25eth0]:3128",
        "http://nutzer:geheim@[fe80::1%25eth0]:3128",
        "http://nutzer:geheim@[fe80::1%5]:3128",
        "http://m\u00FCller.example:3128",
        "http://@proxy.firma.example:3128",
        "http://proxy.firma.example:3128",
    ];

    /// <summary>
    /// <c>@</c> hinter dem Host, in Pfad, Query und Fragment, mit und ohne Zugangsdaten davor. Ebenso in der Klammer einer
    /// IPv6-Adresse (FIX-PROXYZONE): In der Zone steht es noch in <see cref="Uri.IdnHost"/>, hinter <c>/64</c> in keinem Teil der
    /// <see cref="Uri"/>. Der breite Schrägstrich <c>\uFF0F</c> hat keine DNS-Form. Die letzten vier sind B7: ein nicht kodiertes
    /// Zeichen im Passwort, .NET liest den Nutzer als Host und den Anfang des Passworts als Port.
    /// </summary>
    public static TheoryData<string> Misleading =>
    [
        "http://fremd.example:8080/@proxy.firma.example:3128",
        "http://fremd.example:8080/pfad@proxy.firma.example:3128",
        "http://fremd.example?@proxy.firma.example:3128",
        "http://fremd.example:8080/?a=b@proxy.firma.example:3128",
        "http://fremd.example#@proxy.firma.example:3128",
        "http://fremd.example:8080/#a@b@proxy.firma.example:3128",
        "http://nutzer:geheim@fremd.example:8080/@proxy.firma.example:3128",
        "http://nutzer:geheim@fremd.example?@proxy.firma.example:3128",
        "http://nutzer:geheim@fremd.example#@proxy.firma.example:3128",
        "http://x@[2001:db8::1%25@proxy.firma.example]:3128",
        "http://x@[2001:db8::1/64%25@proxy.firma.example]:3128",
        "http://x@[2001:db8::1/64%25@[2001:db8::2]:3128",
        "http://[2001:db8::1/64%25@proxy.firma.example#]:3128",
        "http://[2001:db8::1/64%25://@proxy.firma.example#]:3128",
        "http://@[2001:db8::1/64%25@proxy.firma.example]:3128",
        "http://fremd.example\uFF0Fproxy.firma.example:3128",
        "http://nutzer:1234/geheim@proxy.firma.example:3128",
        "http://nutzer:1234?geheim@proxy.firma.example:3128",
        "http://nutzer:1234#geheim@proxy.firma.example:3128",
        "http://nutzer/geheim@proxy.firma.example:3128",
    ];

    /// <summary>Gespeichert auch ohne <c>http://</c> bzw. mit SOCKS nutzbar, als neuer Wert ungültig.</summary>
    public static TheoryData<string> MisleadingStored =>
    [
        "fremd.example:8080/@proxy.firma.example:3128",
        "nutzer:geheim@fremd.example:8080/@proxy.firma.example:3128",
        "nutzer:1234/geheim@proxy.firma.example:3128",
        "socks5://fremd.example:1080/@proxy.firma.example:3128",
        "socks5://x@[2001:db8::1%25@proxy.firma.example]:1080",
    ];

    /// <summary>
    /// Nimmt .NET gar nicht an: mehrere <c>@</c> vor dem Host, Buchstaben als Port. In den vier mit <c>nutzer:geheim</c> ohne
    /// <c>@</c> ist das trennende <c>@</c> kodiert (<c>%40</c>), vergessen oder das breite <c>\uFF20</c> (Prüfer C2). Zuletzt
    /// SOCKS ohne Port (C3 b) und ein Text, an dem <see cref="Uri.TryCreate(string, UriKind, out Uri)"/> selbst wirft (C4).
    /// </summary>
    public static TheoryData<string> Broken =>
    [
        "http://nutzer:abc@geheim@proxy.firma.example:3128",
        "http://fremd.example:8080@nutzer:geheim@proxy.firma.example:3128",
        "http://nutzer:abc/geheim@proxy.firma.example:3128",
        "http://fremd.example\\@proxy.firma.example:3128",
        "nutzer://geheim@proxy.firma.example:3128",
        "http://nutzer:geheim%40proxy.firma.example:3128",
        "nutzer:geheim%40proxy.firma.example:3128",
        "http://nutzer:geheim",
        "http://nutzer:geheim\uFF20proxy.firma.example:3128",
        "socks5://nutzer:geheim@proxy.firma.example",
        "///\u202E",
    ];

    private static string Json(string text) => JsonSerializer.Serialize(text);

    private static WhisperLoomSettings With(string url, string mode = "manual") =>
        SettingsJson.Deserialize($$$"""{"stt":{"providerId":"groq"},"desktop":{"proxyMode":"{{{mode}}}","proxyUrl":{{{Json(url)}}} }}""");

    private static string FileWith(string url) => $$$"""{"schemaVersion":1,"desktop":{"proxyMode":"manual","proxyUrl":{{{Json(url)}}} }}""";

    private static SettingsChange Url(ImportPreview preview) => Assert.Single(preview.Changes, c => c.Path == "desktop.proxyUrl");

    /// <summary>Host und Port; bei IPv6 nennt nur <see cref="Uri.IdnHost"/> auch die Zone (FIX-PROXYSTART D2).</summary>
    private static string Server(Uri uri) => $"{uri.Authority} ({uri.IdnHost})";

    /// <summary>Host und Port, die ein Leser der Zeile entnimmt: die gezeigte Adresse, so gelesen wie die App sie liest; null = keiner.</summary>
    private static string? ShownHost(string? shown)
    {
        var text = JsonSerializer.Deserialize<string>(shown!)!;
        text = text.Contains("://", StringComparison.Ordinal) ? text : "http://" + text;
        return text.EndsWith("***", StringComparison.Ordinal) ? null : ProxyAddress.Target(text) is { } read ? Server(read) : $"unlesbar: {text}";
    }

    /// <summary>Host und Port des Proxys im Handler.</summary>
    private static string HandlerHost(string url)
    {
        using var handler = (SocketsHttpHandler)Http.CreateHandler(new HttpProxyOptions(ProxyMode.Manual, url));
        return Server(Assert.IsType<WebProxy>(handler.Proxy).Address!);
    }

    [Theory]
    [MemberData(nameof(Usable))]
    [MemberData(nameof(Misleading))]
    [MemberData(nameof(MisleadingStored))]
    [MemberData(nameof(Broken))]
    [InlineData("nutzer:geheim@proxy.firma.example:3128")]
    [InlineData("socks5://nutzer:geheim@proxy.firma.example:1080")]
    public void Der_gezeigte_Host_ist_der_benutzte(string url)
    {
        var neu = Url(SyncFixtures.Import(FileWith(url), With(Other)));
        var old = Url(SyncFixtures.Import(FileWith(Other), With(url)));

        var used = ProxyAddress.Target(url) is { } target ? Server(target) : null;
        Assert.Equal((used, used), (ShownHost(neu.New), ShownHost(old.Old)));
    }

    [Theory]
    [MemberData(nameof(Usable))]
    public void Echte_Zugangsdaten_gelten_weiter_und_bleiben_verdeckt(string url)
    {
        var preview = SyncFixtures.Import(FileWith(url), With(Other));
        var plan = Provisioning.Plan(With(Other), SyncDocument.Parse(FileWith(url)), []);

        Assert.True(preview.CanApply, string.Join("; ", preview.Errors));
        Assert.True(plan.CanApply, string.Join("; ", plan.Errors));
        Assert.Equal(url, preview.Settings!.Extra!["desktop"].GetProperty("proxyUrl").GetString());
        Assert.Equal(HandlerHost(url), ShownHost(Url(preview).New));
        AssertNoCredentials(url, Url(preview).New!);
    }

    /// <summary>Der rohe Text der Zeile, wie Fenster und <c>import</c> ihn ausgeben: Aus „…“ machte JSON dort <c>\u2026</c> (Prüfer E1).</summary>
    [Fact]
    public void Der_Platzhalter_ist_in_der_Zeile_lesbar()
    {
        var preview = SyncFixtures.Import(FileWith("http://nutzer:1234/geheim%40proxy.firma.example:3128"), With(Other));

        Assert.Equal("\"http://nutzer:1234/...\"", Url(preview).New);
    }

    /// <summary>Eine solche Adresse ist mehrdeutig: Datei, Provisioning und Einstellungsfenster nehmen sie nicht an.</summary>
    [Theory]
    [MemberData(nameof(Misleading))]
    [MemberData(nameof(MisleadingStored))]
    [MemberData(nameof(Broken))]
    public void Mehrdeutige_und_kaputte_Adressen_werden_abgelehnt(string url)
    {
        var preview = SyncFixtures.Import(FileWith(url), With(Other), storedKeys: [SecretNames.Stt]);
        var plan = Provisioning.Plan(With(Other), SyncDocument.Parse(FileWith(url)), [SecretNames.Stt]);

        Assert.False(preview.CanApply);
        Assert.False(plan.CanApply);
        Assert.StartsWith("desktop.proxyUrl:", Assert.Single(preview.Errors), StringComparison.Ordinal);
        Assert.False(ProxyAddress.IsValid(url));
        Assert.DoesNotContain("firma", Url(preview).New!, StringComparison.Ordinal);
        AssertNoCredentials(url, string.Join('\n', [Url(preview).New!, .. preview.Errors, .. plan.Errors, .. preview.DroppedKeys.Select(d => d.Target), .. plan.DroppedKeys.Select(d => d.Target)]));
    }

    /// <summary>
    /// B7 bei einem schon gespeicherten Wert: Schaltet eine Datei nur auf „Eigener Proxy“, nannte die Meldung zum gelöschten Key
    /// <c>Proxy http://nutzer:1234</c>. Die App nutzt die Adresse nicht mehr (System-Proxy mit Hinweis), der Key bleibt.
    /// </summary>
    [Theory]
    [MemberData(nameof(Misleading))]
    [MemberData(nameof(MisleadingStored))]
    public void Eine_gespeicherte_mehrdeutige_Adresse_ist_kein_Ziel_fuer_Keys(string url)
    {
        var preview = SyncFixtures.Import("""{"desktop":{"proxyMode":"manual"}}""", With(url, "system"), storedKeys: [SecretNames.Stt]);

        Assert.True(preview.CanApply, string.Join("; ", preview.Errors));
        Assert.Empty(preview.DroppedKeys);
        Assert.False(ProxyAddress.IsUsable(url));
    }

    private static void AssertNoCredentials(string url, string text)
    {
        foreach (var part in new[] { "nutzer", "passwort", "geheim", "ge%40heim", "he%3Fim", "1234" }.Where(p => url.Contains(p, StringComparison.Ordinal)))
        {
            Assert.DoesNotContain(part, text, StringComparison.Ordinal);
        }
    }
}
