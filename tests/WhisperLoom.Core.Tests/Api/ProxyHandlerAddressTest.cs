using System.Collections.Concurrent;
using System.Net;
using System.Text;
using WhisperLoom.Core.Api;
using WhisperLoom.Core.Tests.Support;

namespace WhisperLoom.Core.Tests.Api;

/// <summary>
/// FIX-PROXYSTART: Jede Adresse, die <see cref="ProxyAddress.Target"/> annimmt, ergibt einen Handler für genau diesen Host. Eine
/// Ausnahme an dieser Stelle verhinderte den Start der App.
/// </summary>
public class ProxyHandlerAddressTest
{
    private static Uri HandlerAddress(string address)
    {
        using var handler = (SocketsHttpHandler)Http.CreateHandler(new HttpProxyOptions(ProxyMode.Manual, address));
        return Assert.IsType<WebProxy>(handler.Proxy).Address!;
    }

    /// <summary>
    /// .NET entfernt Richtungszeichen aus dem Namen, übrig bleibt eine leere Stelle (<c>.a</c>). <c>UriBuilder</c> las das nicht
    /// mehr und warf <see cref="UriFormatException"/>, aber nur mit Zugangsdaten in der Adresse (Prüfer D1).
    /// </summary>
    [Theory]
    [InlineData("http://x@\u202E.a:3128", ".a")]
    [InlineData("http://\u202E.a:3128", ".a")]
    [InlineData("http://nutzer:geheim@proxy.\u200E.firma.example:3128", "proxy..firma.example")]
    [InlineData("nutzer:geheim@proxy.\u200E.firma.example:3128", "proxy..firma.example")]
    [InlineData("socks5://nutzer:geheim@\u202E.a:3128", ".a")]
    public void Unsichtbare_Zeichen_im_Namen_werfen_nicht(string address, string host)
    {
        Assert.True(ProxyAddress.IsUsable(address));

        var used = HandlerAddress(address);

        Assert.Equal((host, 3128, ""), (used.IdnHost, used.Port, used.UserInfo));
    }

    /// <summary>D2: Mit Zugangsdaten fehlte die Zone, unter Linux scheiterte damit jede Verbindung zu einer Link-Local-Adresse.</summary>
    [Theory]
    [InlineData("http://nutzer:geheim@[fe80::1%5]:3128", "fe80::1%5")]
    [InlineData("http://[fe80::1%5]:3128", "fe80::1%5")]
    [InlineData("nutzer:geheim@[fe80::1%5]:3128", "fe80::1%5")]
    [InlineData("socks5://nutzer:geheim@[fe80::1%25eth0]:3128", "fe80::1%eth0")]
    [InlineData("http://nutzer:geheim@[::1]:3128", "::1")]
    public void Die_Zone_einer_IPv6_Adresse_bleibt(string address, string host)
    {
        var used = HandlerAddress(address);

        Assert.Equal((host, 3128, ""), (used.IdnHost, used.Port, used.UserInfo));
        Assert.Equal(host, ProxyAddress.Target(address)?.IdnHost);
    }

    /// <summary>
    /// Ohne die Zugangsdaten liest .NET <c>socks5://h:/</c> als Laufwerk, der Host ist dann leer. Die Adresse zählt deshalb mit
    /// Zugangsdaten genauso wenig wie ohne; der Handler hätte sonst keinen Host.
    /// </summary>
    [Theory]
    [InlineData("socks5://x@h:/")]
    [InlineData("socks5://h:/")]
    public void Ein_Buchstabe_mit_leerem_Port_ist_kein_Proxy(string address) => Assert.False(ProxyAddress.IsUsable(address));

    [Theory]
    [InlineData("http://x@h:/", "http://h/")]
    [InlineData(" http://x@proxy.example:3128 ", "http://proxy.example:3128/")]
    [InlineData("http://x@proxy.example:3128/proxy.pac", "http://proxy.example:3128/proxy.pac")]
    public void Weitere_Formen_mit_Zugangsdaten_laufen_wie_vorher(string address, string expected) => Assert.Equal(expected, HandlerAddress(address).ToString());

    /// <summary>
    /// D4: Hinter Host und Port steht in der Liste nur <c>/...</c>. Dort landet ein Passwort mit <c>/</c>, <c>?</c> oder <c>#</c>,
    /// wenn das <c>@</c> kodiert ist, und bei <c>[2001:db8::1]proxy:3128</c> ein Name, der wie der Proxy aussieht (benutzt wird Port 80).
    /// </summary>
    [Theory]
    [InlineData("http://nutzer:1234/geheim%40proxy.firma.example:3128", "http://nutzer:1234/...")]
    [InlineData("http://nutzer:1234?geheim%40proxy.firma.example:3128", "http://nutzer:1234/...")]
    [InlineData("http://nutzer:1234#geheim%40proxy.firma.example:3128", "http://nutzer:1234/...")]
    [InlineData("http://nutzer/geheim%40proxy.firma.example:3128", "http://nutzer:80/...")]
    [InlineData("nutzer:1234/geheim%40proxy.firma.example:3128", "nutzer:1234/...")]
    [InlineData("http://nutzer:geheim@fremd.example:8080/%40proxy.firma.example:3128", "http://***@fremd.example:8080/...")]
    [InlineData("http://[2001:db8::1]proxy.firma.example:3128", "http://[2001:db8::1]:80/...")]
    [InlineData("http://x@[2001:db8::1]proxy.firma.example:3128", "http://***@[2001:db8::1]:80/...")]
    [InlineData("http://[2001:db8::1]3128", "http://[2001:db8::1]:80/...")]
    [InlineData("http://[2001:db8::1/64]:3128", "http://[2001:db8::1]:3128")]
    [InlineData("socks5://proxy.firma.example:1080/geheim", "socks5://proxy.firma.example:1080/...")]
    [InlineData("proxy.firma.example:3128/proxy.pac", "proxy.firma.example:3128/...")]
    public void Hinter_Host_und_Port_steht_nur_ein_Platzhalter(string address, string shown) => Assert.Equal(shown, ProxyAddress.WithoutCredentials(address));

    /// <summary>
    /// Host und Port erscheinen, wie die App sie nutzt, auch ein Standard-Port, der nicht in der Adresse steht, und die Zone. Ob er
    /// erscheint, hängt nie am Passwort: <c>nutzer:80geheim@</c> verriet sonst dessen Anfang (Prüfer E3).
    /// </summary>
    [Theory]
    [InlineData("", "")]
    [InlineData("http://proxy.firma.example:3128", "http://proxy.firma.example:3128")]
    [InlineData("http://proxy.firma.example:3128/", "http://proxy.firma.example:3128/")]
    [InlineData("https://proxy.firma.example", "https://proxy.firma.example:443")]
    [InlineData("http://proxy.firma.example/", "http://proxy.firma.example:80/")]
    [InlineData("http://proxy.firma.example:80", "http://proxy.firma.example:80")]
    [InlineData("https://nutzer:geheim@proxy.firma.example:443", "https://***@proxy.firma.example:443")]
    [InlineData("http://nutzer:80geheim@proxy.firma.example", "http://***@proxy.firma.example:80")]
    [InlineData("http://nutzer:geheim@proxy.firma.example", "http://***@proxy.firma.example:80")]
    [InlineData("http://[2001:db8::80]", "http://[2001:db8::80]:80")]
    [InlineData("socks5://proxy.firma.example:1080", "socks5://proxy.firma.example:1080")]
    [InlineData("proxy.firma.example:3128", "proxy.firma.example:3128")]
    [InlineData("http://nutzer:geheim@[fe80::1%5]:3128", "http://***@[fe80::1%5]:3128")]
    [InlineData("http://m\u00FCller.example:3128", "http://m\u00FCller.example:3128")]
    [InlineData(" http://nutzer:geheim@proxy.firma.example:3128 ", "http://***@proxy.firma.example:3128")]
    [InlineData("http://3232235777:3128", "http://192.168.1.1:3128")]
    public void Host_und_Port_bleiben_lesbar(string address, string shown) => Assert.Equal(shown, ProxyAddress.WithoutCredentials(address));

    /// <summary>
    /// Alle Kombinationen aus Schema, Zugangsdaten, Host, Port und Rest: Was als nutzbar gilt, wirft nicht, der Handler kennt keine
    /// Zugangsdaten, sein Host ist der, den <see cref="WebProxy"/> aus der ganzen Adresse liest (die Zone ohne <c>%25</c>), und die Anzeige nennt denselben Host
    /// und Port, dahinter höchstens <c>/...</c>.
    /// </summary>
    [Fact]
    public void Jede_nutzbare_Adresse_ergibt_einen_Handler_fuer_den_gezeigten_Host()
    {
        string[] schemes = ["http://", "https://", "socks5://", "socks4a://", "HTTP://", " http://", ""];
        string[] users = ["", "x@", "nutzer:geheim@", "n%40f:ge%2Fh@", "@", ":@", "\u202Ex:y@"];
        string[] hosts = ["proxy.firma.example", "h", ".a", "\u202E.a", "proxy.\u200E.firma.example", "a\u200Bb.example", "m\u00FCller.example", "\uFF0Fa", "10.0.0.9", "3232235777", "[::1]", "[fe80::1%5]", "[fe80::1%25eth0]", "[2001:db8::1/64]"];
        string[] ports = ["", ":", ":3128", ":80", ":443", "3128"];
        string[] tails = ["", "/", "/pfad", "?q=1", "#f", "/geheim%40proxy.firma.example:3128", "/\u202Ea", "//"];
        var wrong = new List<string>();
        var usable = 0;
        foreach (var address in from s in schemes from u in users from h in hosts from p in ports from t in tails select s + u + h + p + t)
        {
            if (ProxyAddress.Target(address) is not { } target)
            {
                continue;
            }
            usable++;
            try
            {
                var used = HandlerAddress(address);
                var whole = new WebProxy(address).Address!;
                var shown = ProxyAddress.WithoutCredentials(address);
                // „.a“ (nach dem Entfernen des Richtungszeichens) liest .NET kein zweites Mal: Dann zählt der Text.
                var read = ProxyAddress.Target((shown.Contains("://", StringComparison.Ordinal) ? "" : "http://") + (shown.EndsWith("/...", StringComparison.Ordinal) ? shown[..^3] : shown));
                var same = read is null ? (used.Host.StartsWith('.') || used.Host.Contains("..", StringComparison.Ordinal)) && shown.Contains(used.Authority, StringComparison.Ordinal)
                    : (read.Scheme, read.IdnHost, read.Port, read.PathAndQuery.Trim('/'), read.Fragment) == (used.Scheme, used.IdnHost, used.Port, "", "");
                if (used.UserInfo.Length > 0 || used != target || used.IdnHost != target.IdnHost ||
                    (whole.Scheme, whole.IdnHost.Replace("%25", "%", StringComparison.Ordinal), whole.Port) != (used.Scheme, used.IdnHost, used.Port) || !same)
                {
                    wrong.Add($"{address} → {shown}, Handler {used}");
                }
            }
            catch (UriFormatException e)
            {
                wrong.Add($"{address} → {e.GetType().Name}");
            }
        }

        Assert.True(wrong.Count == 0, $"{wrong.Count} von {usable} falsch:\n{string.Join('\n', wrong.Take(10))}");
        Assert.InRange(usable, 10_000, int.MaxValue);
    }

    /// <summary>Eine nicht nutzbare Adresse ergibt nie einen Handler ohne Proxy; die Ausnahme nennt die Adresse nicht.</summary>
    [Theory]
    [InlineData("C:\\x")]
    [InlineData("http://nutzer:1234/geheim@proxy.example:3128")]
    [InlineData("socks5://nutzer:geheim@proxy.example")]
    [InlineData("///\u202E")]
    public void Eine_nicht_nutzbare_Adresse_wird_nie_still_zu_keinem_Proxy(string address)
    {
        var e = Assert.Throws<UriFormatException>(() => HandlerAddress(address));

        Assert.DoesNotContain("geheim", e.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Verlangt der Proxy eine Anmeldung, bekommt er genau die ausdrücklich gesetzten Zugangsdaten, auch mit <c>%40</c> darin. Die aus
    /// der Adresse sendet .NET nie (<c>docs/proxy.md</c>).
    /// </summary>
    [Theory]
    [InlineData("http://", "nutzer", "geheim", "nutzer:geheim")]
    [InlineData("http://", "nutzer%40firma", "ge%40heim%2F", "nutzer%40firma:ge%40heim%2F")]
    [InlineData("http://anderer:fal%40sch@", "nutzer@firma", "ge@h/e?i#m:", "nutzer@firma:ge@h/e?i#m:")]
    [InlineData("anderer:fal%40sch@", "nutzer", "geheim", "nutzer:geheim")]
    [InlineData("http://anderer:fal%40sch@", "", "", null)]
    public async Task Am_Proxy_kommen_genau_die_gesetzten_Zugangsdaten_an(string before, string user, string password, string? expected)
    {
        await using var proxy = new FakeServer();
        var seen = new ConcurrentQueue<string>();
        proxy.Map("http://ziel.invalid/", r =>
        {
            if (r.Header("Proxy-Authorization") is not { } sent)
            {
                return new FakeResponse(407, "", "Proxy-Authenticate: Basic realm=\"test\"\r\n");
            }
            seen.Enqueue(Encoding.UTF8.GetString(Convert.FromBase64String(sent["Basic ".Length..])));
            return new FakeResponse(200, "ueber den Proxy");
        });
        using var http = Http.CreateClient(new HttpProxyOptions(ProxyMode.Manual, $"{before}127.0.0.1:{proxy.Port}", UseDefaultCredentials: false, user, password));

        using var response = await http.GetAsync("http://ziel.invalid/", TestContext.Current.CancellationToken);

        Assert.Equal(expected is null ? HttpStatusCode.ProxyAuthenticationRequired : HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(expected is null ? [] : [expected], seen);
    }
}
