using System.Text.Json;
using WhisperLoom.Core.Api;

namespace WhisperLoom.Core.Tests.Api;

/// <summary>
/// Nr. 109: Das Portal des Firmen-Servers prüft <c>desktop.proxyUrl</c> selbst (<c>katalog.proxy_adresse_ok</c>). Dieselbe Tabelle
/// prüft dort <c>server/tests/test_proxy_adresse.py</c>: Was das Portal annimmt, muss die App annehmen.
/// </summary>
public class ProxyAddressPortalTest
{
    private sealed record Row(string Address, bool App, bool Portal);

    [Fact]
    public void Die_App_urteilt_wie_in_der_gemeinsamen_Tabelle()
    {
        var file = Path.Combine(AppContext.BaseDirectory, "fixtures", "proxy-addresses.json");
        var rows = JsonSerializer.Deserialize<List<Row>>(File.ReadAllText(file), JsonSerializerOptions.Web)!;

        Assert.True(rows.Count > 20);
        Assert.Equal(rows.Select(r => (r.Address, r.App)), rows.Select(r => (r.Address, ProxyAddress.IsValid(r.Address))));
        Assert.DoesNotContain(rows, r => r.Portal && !r.App);
    }
}
