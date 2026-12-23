using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.Core.Tests.Settings;

/// <summary>
/// FIX-PROXY: Für gespeicherte Keys zählt der Proxy, den die App anspricht, nicht die Schreibweise der Adresse. Ergänzt die IT
/// nur <c>http://</c>, bleiben die Keys; ein anderer Host, Port oder ein anderes Schema verwirft sie wie bisher.
/// </summary>
public class ProxySpellingKeyTest
{
    private static WhisperLoomSettings With(string url, string mode = "manual") =>
        SettingsJson.Deserialize($$$"""{"stt":{"providerId":"groq"},"desktop":{"proxyMode":"{{{mode}}}","proxyUrl":{{{Json(url)}}} }}""");

    private static string Json(string text) => System.Text.Json.JsonSerializer.Serialize(text);

    private static IReadOnlyList<KeyDrop> Dropped(WhisperLoomSettings before, WhisperLoomSettings after) =>
        KeyRoutes.Dropped(before, after, [SecretNames.Stt]);

    /// <summary>Alte Form auf neue Form desselben Proxys, über die echten Wege Import und Provisioning.</summary>
    [Theory]
    [InlineData("proxy.example:3128", "http://proxy.example:3128")]
    [InlineData("Proxy.Example:3128", "http://proxy.example:3128")]
    [InlineData("proxy.example:3128", "HTTP://PROXY.EXAMPLE:3128/")]
    [InlineData("proxy.example:3128/", "http://proxy.example:3128")]
    [InlineData("proxy.example:80", "http://proxy.example")]
    [InlineData("http://proxy.example:80", "http://proxy.example/")]
    [InlineData("https://proxy.example", "https://proxy.example:443")]
    [InlineData("nutzer:geheim@proxy.example:3128", "http://nutzer:geheim@proxy.example:3128")]
    [InlineData("nutzer:geheim@proxy.example:3128", "http://proxy.example:3128")]
    public void Derselbe_Proxy_in_anderer_Schreibweise_behaelt_die_Keys(string before, string after)
    {
        var json = $$$"""{"schemaVersion":1,"desktop":{"proxyMode":"manual","proxyUrl":{{{Json(after)}}} }}""";

        var preview = SyncFixtures.Import(json, With(before), storedKeys: [SecretNames.Stt]);
        var plan = Provisioning.Plan(With(before), SyncDocument.Parse(json), [SecretNames.Stt]);

        Assert.True(preview.CanApply, string.Join("; ", preview.Errors));
        Assert.True(plan.CanApply, string.Join("; ", plan.Errors));
        Assert.Empty(preview.DroppedKeys);
        Assert.Empty(plan.DroppedKeys);
        Assert.Empty(Dropped(With(after), With(before)));
    }

    /// <summary>
    /// Gegenprobe. Die letzten Fälle nutzte die App nie als eigenen Proxy (es galt der System-Proxy): Mit <c>http://</c> geht der
    /// Key dort zum ersten Mal über diesen Proxy.
    /// </summary>
    [Theory]
    [InlineData("proxy.example:3128", "http://anderer.example:3128")]
    [InlineData("proxy.example:3128", "http://proxy.example.angreifer.example:3128")]
    [InlineData("proxy.example:3128", "http://proxy.example:8080")]
    [InlineData("proxy.example:3128", "http://proxy.example")]
    [InlineData("proxy.example:3128", "proxy.example:8080")]
    [InlineData("proxy.example:3128", "https://proxy.example:3128")]
    [InlineData("proxy.example:3128", "socks5://proxy.example:3128")]
    [InlineData("socks5://proxy.example:3128", "http://proxy.example:3128")]
    [InlineData("nutzer:geheim@proxy.example:3128", "http://nutzer:geheim@anderer.example:3128")]
    [InlineData("proxy.example:3128", "http://proxy.example:3128@anderer.example:3128")]
    [InlineData("proxy.example", "http://proxy.example")]
    [InlineData("10.0.0.9:3128", "http://10.0.0.9:3128")]
    [InlineData(" proxy.example:3128", "http://proxy.example:3128")]
    public void Ein_anderer_Proxy_verwirft_die_Keys(string before, string after) =>
        Assert.Equal([SecretNames.Stt], Dropped(With(before), With(after)).Select(d => d.Name));

    [Theory]
    [InlineData("system")]
    [InlineData("off")]
    public void Von_keinem_eigenen_Proxy_zu_einem_verwirft_die_Keys(string mode)
    {
        var drop = Assert.Single(Dropped(With("proxy.example:3128", mode), With("http://proxy.example:3128")));

        Assert.Equal(new KeyDrop(SecretNames.Stt, "Proxy http://proxy.example:3128"), drop);
        Assert.Equal("Proxy http://proxy.example:3128", Assert.Single(Dropped(With("proxy.example:3128", mode), With("proxy.example:3128"))).Target);
    }

    [Theory]
    [InlineData("nutzer:geheim@proxy.example:3128")]
    [InlineData("http://nutzer:geheim@proxy.example:3128")]
    public void Das_neue_Ziel_nennt_den_Host_ohne_Zugangsdaten(string url)
    {
        var preview = SyncFixtures.Import("""{"desktop":{"proxyMode":"manual"}}""", With(url, "system"), storedKeys: [SecretNames.Stt]);

        Assert.Equal("Proxy http://proxy.example:3128", Assert.Single(preview.DroppedKeys).Target);
    }

    /// <summary>Alte und neue Adresse in der Änderungsliste (CLI <c>import</c>, Vorschau im Fenster): Host ja, Zugangsdaten nie.</summary>
    [Theory]
    [InlineData("http://nutzer:geheim@proxy.example:3128", "http://***@proxy.example:3128")]
    [InlineData("nutzer:geheim@proxy.example:3128", "***@proxy.example:3128")]
    [InlineData("HTTP://nutzer:geheim@proxy.example:3128/", "HTTP://***@proxy.example:3128/")]
    [InlineData("http://nutzer:abc@geheim@proxy.example:3128", "http://***@proxy.example:3128")]
    [InlineData("http://nutzer:abc/geheim@proxy.example:3128", "http://***@proxy.example:3128")]
    [InlineData("nutzer://geheim@proxy.example:3128", "***@proxy.example:3128")]
    [InlineData("http://proxy.example:3128", "http://proxy.example:3128")]
    public void Die_Aenderungsliste_nennt_keine_Zugangsdaten(string url, string shown)
    {
        const string other = "http://anderer.example:8080";

        var old = Url(SyncFixtures.Import($$$"""{"desktop":{"proxyUrl":"{{{other}}}"}}""", With(url)));
        var neu = Url(SyncFixtures.Import($$$"""{"desktop":{"proxyUrl":{{{Json(url)}}} }}""", With(other)));
        var locked = Url(SyncFixtures.Import($$$"""{"desktop":{"proxyUrl":{{{Json(url)}}} }}""", With(other), new PolicySettings { Locked = ["desktop.proxyUrl"] }));

        Assert.Equal((Json(shown), Json(other)), (old.Old, old.New));
        Assert.Equal((Json(other), Json(shown)), (neu.Old, neu.New));
        Assert.Equal((Json(other), Json(shown), true), (locked.Old, locked.New, locked.Locked));
    }

    [Theory]
    [InlineData("""["http://nutzer:geheim@proxy.example:3128"]""")]
    [InlineData("""{"a":"http://nutzer:geheim@proxy.example:3128"}""")]
    public void Falscher_Typ_nennt_auch_keine_Zugangsdaten(string value)
    {
        var preview = SyncFixtures.Import($$$"""{"desktop":{"proxyUrl":{{{value}}} }}""", With("http://anderer.example:8080"));

        Assert.NotEmpty(preview.Changes);
        Assert.DoesNotContain(preview.Changes, c => $"{c.Old}{c.New}".Contains("geheim", StringComparison.Ordinal));
    }

    /// <summary>Die App liest den Feldnamen ohne Rücksicht auf Groß-/Kleinschreibung; die Anzeige auch.</summary>
    [Fact]
    public void Andere_Schreibweise_des_Feldnamens_nennt_keine_Zugangsdaten()
    {
        var current = SettingsJson.Deserialize("""{"desktop":{"proxyMode":"manual","ProxyURL":"http://nutzer:geheim@proxy.example:3128"}}""");

        var preview = SyncFixtures.ImportBehindBoundary("""{"desktop":{"ProxyURL":"http://anderer.example:8080"}}""", current);

        Assert.Equal(Json("http://***@proxy.example:3128"), Assert.Single(preview.Changes).Old);
    }

    private static SettingsChange Url(ImportPreview preview) => Assert.Single(preview.Changes, c => c.Path == "desktop.proxyUrl");
}
