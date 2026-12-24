using System.Net;
using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Tests.Support;

namespace WhisperLoom.Core.Tests.Api;

/// <summary>Die Zone einer IPv6-Proxy-Adresse und der Rest hinter Host und Port in der Meldung zu HTTP 407.</summary>
public class ProxyZoneTest
{
    /// <summary>
    /// Der Verbindungsaufbau versteht die Zone nur unkodiert, und unter Windows nur an einer Link-Local-Adresse: Mit <c>%25</c> bzw. an
    /// <c>[::1%1]</c> scheiterte jeder Aufruf. Zuletzt Schnittstelle 25: Hinter <c>%25</c> steht dort nichts.
    /// </summary>
    [Theory]
    [InlineData("http://nutzer:geheim@[fe80::1%255]:3128", "fe80::1%5", "http://***@[fe80::1%5]:3128")]
    [InlineData("http://[fe80::1%25eth0]:3128", "fe80::1%eth0", "http://[fe80::1%eth0]:3128")]
    [InlineData("nutzer:geheim@[fe80::1%25br-lan]:3128", "fe80::1%br-lan", "***@[fe80::1%br-lan]:3128")]
    [InlineData("http://[fe80::1%25eth0.100]:3128", "fe80::1%eth0.100", "http://[fe80::1%eth0.100]:3128")]
    [InlineData("http://nutzer:geheim@[::1%1]:3128", "::1", "http://***@[::1]:3128")]
    [InlineData("http://[::1%251]:3128", "::1", "http://[::1]:3128")]
    [InlineData("http://[2001:db8::1%25eth0]:3128", "2001:db8::1", "http://[2001:db8::1]:3128")]
    [InlineData("http://[fe80::1%25]:3128", "fe80::1%25", "http://[fe80::1%2525]:3128")]
    public void The_zone_is_passed_on_the_way_a_connection_needs_it(string address, string host, string shown)
    {
        using var handler = (SocketsHttpHandler)Http.CreateHandler(new HttpProxyOptions(ProxyMode.Manual, address));

        Assert.Equal((host, 3128), (Assert.IsType<WebProxy>(handler.Proxy).Address!.IdnHost, ProxyAddress.Target(address)!.Port));
        Assert.Equal(shown, ProxyAddress.WithoutCredentials(address));
        // Die gezeigte Adresse nennt wieder denselben Host.
        Assert.Equal(host, ProxyAddress.Target(shown.Contains("://", StringComparison.Ordinal) ? shown : "http://" + shown)!.IdnHost);
    }

    /// <summary>In der Zone steht ein zweiter Host oder beliebiger Text; benutzt würde die Adresse davor.</summary>
    [Theory]
    [InlineData("http://[fe80::1%25proxy.firma.example]:3128")]
    [InlineData("http://[fe80::1%proxy.firma.example]:3128")]
    [InlineData("http://nutzer:geheim@[2001:db8::1%25proxy.firma.example]:3128")]
    [InlineData("http://[fe80::1%proxy.firma.example:3128#]:80")]
    [InlineData("http://[fe80::1%25proxy:3128]:80")]
    [InlineData("http://[fe80::1%2510.0.0.5]:3128")]
    [InlineData("http://[fe80::1%10.0.0.5]:3128")]
    [InlineData("http://[fe80::1%25a.10.0.0.5]:3128")]
    [InlineData("http://[fe80::1/64%25proxy.firma.example]:3128")]
    [InlineData("http://nutzer:geheim@[2001:db8::1/64%25proxy.firma.example]:3128")]
    [InlineData("http://[fe80::1%25%70roxy]:3128")]
    [InlineData("http://[fe80::1%]:3128")]
    [InlineData("socks5://[fe80::1%25proxy.firma.example]:1080")]
    public void A_zone_that_reads_like_a_host_is_not_a_proxy(string address)
    {
        Assert.False(ProxyAddress.IsUsable(address));
        Assert.False(ProxyAddress.IsValid(address));
        Assert.EndsWith("://***", ProxyAddress.WithoutCredentials(address), StringComparison.Ordinal);
    }

    /// <summary>Text, wie .NET ihn bei einem abgelehnten Tunnel schreibt. Meldungen ohne diesen Wortlaut behalten ihre Pfade.</summary>
    [Theory]
    [InlineData("proxy 'http://nutzer:1234/geheim%40proxy.example:3128' failed with status code '407'.", "proxy 'http://nutzer:1234/...' failed with status code '407'.")]
    [InlineData("proxy 'http://nutzer:1234?geheim%40proxy.example' failed with status code '407'.", "proxy 'http://nutzer:1234/...' failed with status code '407'.")]
    [InlineData("proxy 'http://nutzer:1234/ge'heim%40x' y#z' failed with status code '407'.", "proxy 'http://nutzer:1234/...' failed with status code '407'.")]
    [InlineData("proxy 'http://a:b@proxy.example:3128/geheim' failed with status code '407'.", "proxy 'http://***@proxy.example:3128/...' failed with status code '407'.")]
    [InlineData("proxy 'http://proxy.example:3128/' failed with status code '407'.", "proxy 'http://proxy.example:3128/' failed with status code '407'.")]
    [InlineData("404 (https://feed.example/releases?page=1)", "404 (https://feed.example/releases?page=1)")]
    public void The_rest_behind_host_and_port_is_cut_from_the_message(string message, string shown) => Assert.Equal(shown, ProxyAddress.HideCredentials(message));

    /// <summary>Echte Ablehnung: Der Teil hinter dem Port kann das Ende eines Passworts sein, dessen <c>@</c> kodiert ist.</summary>
    [Fact]
    public async Task The_message_of_a_rejecting_proxy_does_not_name_the_rest()
    {
        await using var proxy = new FakeServer();
        proxy.Map("ziel.invalid", _ => new FakeResponse(407, ""));
        using var http = Http.CreateClient(new HttpProxyOptions(ProxyMode.Manual, $"http://127.0.0.1:{proxy.Port}/geheim%40proxy.example:3128"));

        var e = await Assert.ThrowsAsync<ApiNetworkException>(() =>
            Http.PostAsync(http, "https://ziel.invalid/v1", "test-key-not-real-1", [], "application/json", null, TestContext.Current.CancellationToken));

        Assert.Contains($"127.0.0.1:{proxy.Port}/...", e.Message, StringComparison.Ordinal);
        Assert.Contains("407", e.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("geheim", e.ToString(), StringComparison.Ordinal);
    }
}
