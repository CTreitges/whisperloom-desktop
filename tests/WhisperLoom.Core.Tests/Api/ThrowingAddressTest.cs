using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Pipeline;

namespace WhisperLoom.Core.Tests.Api;

/// <summary>
/// Von Hand kaputt geänderte Einstellungen: An <c>//\u202E</c> wirft .NET schon beim Lesen der Adresse. Aufruf, Netz-Vorprüfung und
/// Vergleich mit dem Firmen-Proxy behandeln sie wie jede andere unbrauchbare Adresse.
/// </summary>
public class ThrowingAddressTest
{
    private const string Broken = "//\u202E";

    [Theory]
    [InlineData(Broken)]
    [InlineData("https://server\uFF1A8000/v1")]
    [InlineData("https://b\u00FCro-.example/v1")]
    public async Task A_call_ends_with_the_usual_network_error(string address)
    {
        using var http = new HttpClient();

        await Assert.ThrowsAsync<ApiNetworkException>(() =>
            Http.PostAsync(http, address, "test-key-not-real-1", [], "application/json", null, TestContext.Current.CancellationToken));
    }

    /// <summary>Modell-Liste: Ein fehlerhafter Server schickt den Aufruf an ein Ziel, das es nicht geben kann.</summary>
    [Theory]
    [InlineData("//")]
    [InlineData("\\\\\u202E")]
    [InlineData("ftp://stt.example/v1")]
    [InlineData("https://server\uFF1A8000/v1")]
    public async Task A_redirect_to_nowhere_ends_with_the_usual_network_error(string target)
    {
        using var http = new HttpClient(new Redirect(target));

        await Assert.ThrowsAsync<ApiNetworkException>(() => Http.GetAsync(http, "https://stt.example/v1/models", "test-key-not-real-1",
            new HttpCallOptions { FollowRedirects = true }, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void It_is_not_a_server_in_the_own_network() => Assert.False(NetworkAvailability.IsOwnNetwork(Broken));

    /// <summary>Das Ergebnis hängt vom Netz dieses Rechners ab; geprüft wird nur, dass eines kommt.</summary>
    [Fact]
    public void The_network_check_gives_an_answer()
    {
        var error = Record.Exception(() => NetworkAvailability.For(Broken, proven: false));

        Assert.Null(error);
    }

    /// <summary>Beim Namen mit breitem Schrägstrich scheitert erst die Umwandlung in ASCII.</summary>
    [Theory]
    [InlineData(Broken)]
    [InlineData("https://fremd\uFF0Fserver.example/api/v1/proxy")]
    public void It_never_counts_as_the_company_proxy(string address)
    {
        const string proxy = "https://firma.example/api/v1/proxy";

        Assert.False(CompanyProvider.Targets(proxy, address));
        Assert.False(CompanyProvider.Targets(address, proxy));
        Assert.True(CompanyProvider.Targets(proxy, proxy + "/"));
    }

    /// <summary>Wie <see cref="HttpClient"/>: Schon das Anlegen der Anfrage an den Namen ohne DNS-Form scheitert.</summary>
    private sealed class Redirect(string target) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            _ = request.RequestUri!.IdnHost;
            var response = new HttpResponseMessage(System.Net.HttpStatusCode.Found);
            response.Headers.TryAddWithoutValidation("Location", target);
            return Task.FromResult(response);
        }
    }
}
