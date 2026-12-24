using System.Collections.Concurrent;
using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Tests.Support;

namespace WhisperLoom.Core.Tests.Api;

/// <summary>FIX-PROXY: Zugangsdaten in der Proxy-Adresse und vertippte Schemas.</summary>
public class ProxyAddressTest
{
    /// <summary>
    /// Verlangt der Proxy eine Anmeldung, nennt .NET in der Meldung die ganze Proxy-Adresse. Diese Meldung sieht der Nutzer
    /// (<see cref="ApiErrors"/>), deshalb darf der Handler Nutzer und Passwort gar nicht erst kennen. Gesendet hat er sie nie.
    /// </summary>
    [Theory]
    [InlineData("http://nutzer:geheim@127.0.0.1:")]
    [InlineData("nutzer:geheim@127.0.0.1:")]
    public async Task Die_Meldung_eines_ablehnenden_Proxys_nennt_keine_Zugangsdaten(string address)
    {
        await using var proxy = new FakeServer();
        var seen = new ConcurrentQueue<FakeRequest>();
        proxy.Map("ziel.invalid", r =>
        {
            seen.Enqueue(r);
            return new FakeResponse(407, "");
        });
        using var http = Http.CreateClient(new HttpProxyOptions(ProxyMode.Manual, address + proxy.Port));

        var e = await Assert.ThrowsAsync<ApiNetworkException>(() =>
            Http.PostAsync(http, "https://ziel.invalid/v1", "test-key-not-real-1", [], "application/json", null, TestContext.Current.CancellationToken));

        Assert.Contains("407", e.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("geheim", e.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("nutzer", e.ToString(), StringComparison.Ordinal);
        Assert.All(seen, r => Assert.Null(r.Header("Proxy-Authorization")));
        Assert.NotEmpty(seen);
    }

    [Fact]
    public void Die_Textform_der_Optionen_nennt_keine_Zugangsdaten()
    {
        var text = new HttpProxyOptions(ProxyMode.Manual, "http://nutzer:geheim@proxy.example:3128").ToString();

        Assert.Contains("proxy.example:3128", text, StringComparison.Ordinal);
        Assert.DoesNotContain("geheim", text, StringComparison.Ordinal);
        Assert.DoesNotContain("nutzer", text, StringComparison.Ordinal);
    }

    /// <summary>FIX-PROXYCRED B2: Texte, wie .NET sie bei einem abgelehnten Tunnel schreibt, und solche ohne Zugangsdaten.</summary>
    [Theory]
    [InlineData("Proxy 'http://nutzer:geheim@proxy.example:3128/' failed with '407'.", "Proxy 'http://***@proxy.example:3128/' failed with '407'.")]
    [InlineData("Proxy 'http://nutzer:ge@heim /'x@proxy.example/' failed", "Proxy 'http://***@proxy.example/' failed")]
    [InlineData("https://ziel.example über http://nutzer:geheim@proxy.example", "https://***@proxy.example")]
    [InlineData("Proxy 'http://proxy.example:3128/' failed with '407'.", "Proxy 'http://proxy.example:3128/' failed with '407'.")]
    [InlineData("No such host is known. (proxy.example:3128)", "No such host is known. (proxy.example:3128)")]
    [InlineData("", "")]
    public void Fremde_Meldungen_verlieren_nur_die_Zugangsdaten(string message, string shown) => Assert.Equal(shown, ProxyAddress.HideCredentials(message));

    /// <summary>
    /// P2: Ohne <c>://</c> machte <c>WebProxy</c> aus dem vertippten Schema den Host (<c>http://htp/…</c>). Solche Adressen gelten
    /// jetzt als unbrauchbar: System-Proxy mit Hinweis und Log. Das gilt auch, wenn weiter hinten ein <c>://</c> steht (FIX-PROXYSTART,
    /// Prüfer E4): Ohne Zugangsdaten bliebe sonst eine andere Adresse übrig als die, die .NET aus dem ganzen Text liest.
    /// </summary>
    [Theory]
    [InlineData("htp:/proxy.example:3128")]
    [InlineData("http:/proxy.example:3128")]
    [InlineData("http:\\\\proxy.example:3128")]
    [InlineData("file:/C:/x")]
    [InlineData("C:/x")]
    [InlineData("http:\\\\x@https://proxy.example:3128")]
    [InlineData("htp:\\\\x@https://proxy.example:3128")]
    [InlineData("http:/\\x@https://proxy.example:3128")]
    [InlineData("http:\\\\nutzer:geheim@proxy.example:3128/://")]
    public void Vertipptes_Schema_ist_kein_Proxy(string address) => Assert.False(ProxyAddress.IsUsable(address));

    /// <summary>C3 b: SOCKS hat keinen Standard-Port. Die Adresse galt als nutzbar, dann scheiterte jeder Aufruf an Port -1.</summary>
    [Theory]
    [InlineData("socks5://proxy.example")]
    [InlineData("socks5://proxy.example/")]
    [InlineData("socks5://proxy.example:")]
    [InlineData("socks5://x@proxy.example:/")]
    [InlineData("socks4://proxy.example")]
    [InlineData("socks4a://nutzer:geheim@proxy.example")]
    [InlineData("socks5://[::1]")]
    public void SOCKS_ohne_Port_ist_kein_Proxy(string address)
    {
        Assert.False(ProxyAddress.IsUsable(address));
        Assert.EndsWith("://***", ProxyAddress.WithoutCredentials(address), StringComparison.Ordinal);
    }

    /// <summary>
    /// C4: An diesen Texten wirft <see cref="Uri.TryCreate(string, UriKind, out Uri)"/> selbst eine
    /// <see cref="IndexOutOfRangeException"/>. Aus <c>settings.json</c> verhinderte das den Start, in einer Datei die Vorschau.
    /// </summary>
    [Theory]
    [InlineData("///\u202E")]
    [InlineData("//\u202E")]
    [InlineData("\\\\\u202E")]
    public void Ein_Text_an_dem_NET_scheitert_ist_kein_Proxy(string address)
    {
        Assert.False(ProxyAddress.IsUsable(address));
        Assert.False(ProxyAddress.IsValid(address));
        Assert.Equal("***", ProxyAddress.WithoutCredentials(address));
    }

    [Theory]
    [InlineData("proxy.example:3128")]
    [InlineData("proxy.example:3128/")]
    [InlineData("nutzer:geheim@proxy.example:3128")]
    [InlineData("nutzer:geheim@proxy.example")]
    [InlineData("http://proxy.example:3128")]
    [InlineData("socks5://proxy.example:1080")]
    public void Laufende_Formen_bleiben_nutzbar(string address) => Assert.True(ProxyAddress.IsUsable(address));
}
