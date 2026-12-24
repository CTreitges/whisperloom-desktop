using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.Core.Tests.Settings;

/// <summary>
/// WL-PROXY: Import und Provisioning prüfen <c>desktop.proxyUrl</c> wie das Einstellungsfenster (leer oder http(s) mit
/// Host). Ein ungültiger Wert lehnt die Datei ab, der bisherige Wert bleibt.
/// </summary>
public class ProxyAddressImportTest
{
    private const string Before = "http://proxy.example:3128";

    /// <summary>An der letzten wirft <c>Uri.TryCreate</c> selbst, die Vorschau brach damit ab (C4).</summary>
    public static TheoryData<string> Invalid =>
        ["C:\\x", "\\\\host\\share", "javascript:alert(1)", "kein-url", "proxy.example:3128", "ftp://proxy.example:21", "http://", "socks5://proxy.example", "///\u202E"];

    private static WhisperLoomSettings Current(string url = Before, string mode = "manual") =>
        SettingsJson.Deserialize($$$"""{"desktop":{"proxyMode":"{{{mode}}}","proxyUrl":{{{Json(url)}}} }}""");

    private static string Json(string text) => System.Text.Json.JsonSerializer.Serialize(text);

    private static string Desktop(WhisperLoomSettings s, string field) => s.Extra!["desktop"].GetProperty(field).GetString()!;

    private static ProvisioningPlan Provision(string json, WhisperLoomSettings current) => Provisioning.Plan(current, SyncDocument.Parse(json), []);

    [Theory]
    [MemberData(nameof(Invalid))]
    public void Import_lehnt_eine_ungueltige_Proxy_Adresse_ab(string url)
    {
        var current = Current();

        var preview = SyncFixtures.Import($$$"""{"language":"en","desktop":{"proxyMode":"manual","proxyUrl":{{{Json(url)}}} }}""", current);

        Assert.False(preview.CanApply);
        Assert.Null(preview.Settings);
        Assert.StartsWith("desktop.proxyUrl:", Assert.Single(preview.Errors), StringComparison.Ordinal);
        Assert.Equal(Before, Desktop(current, "proxyUrl"));
    }

    [Theory]
    [MemberData(nameof(Invalid))]
    public void Provisioning_lehnt_eine_ungueltige_Proxy_Adresse_ab(string url)
    {
        var plan = Provision($$$"""{"schemaVersion":1,"desktop":{"proxyUrl":{{{Json(url)}}} },"policy":{"lockSettings":true}}""", Current());

        Assert.False(plan.CanApply);
        Assert.Null(plan.Settings);
        Assert.StartsWith("desktop.proxyUrl:", Assert.Single(plan.Errors), StringComparison.Ordinal);
    }

    [Fact]
    public void Falscher_Typ_ist_auch_ungueltig() =>
        Assert.StartsWith("desktop.proxyUrl:", Assert.Single(SyncFixtures.Import("""{"desktop":{"proxyUrl":5}}""", Current()).Errors), StringComparison.Ordinal);

    [Fact]
    public void Die_Meldung_nennt_keine_Zugangsdaten_aus_der_Adresse()
    {
        var error = Assert.Single(SyncFixtures.Import("""{"desktop":{"proxyUrl":"ftp://nutzer:geheim@proxy.example"}}""", Current()).Errors);

        Assert.DoesNotContain("geheim", error, StringComparison.Ordinal);
        Assert.DoesNotContain("nutzer", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("http://proxy.example:8080")]
    [InlineData("https://proxy.example")]
    [InlineData("http://10.0.0.9:3128/")]
    [InlineData("http://[::1]:3128")]
    public void Gueltige_Adressen_gelten_wie_vorher(string url)
    {
        var json = $$$"""{"schemaVersion":1,"desktop":{"proxyMode":"manual","proxyUrl":{{{Json(url)}}} }}""";

        var preview = SyncFixtures.Import(json, Current());
        var plan = Provision(json, Current());

        Assert.True(preview.CanApply, string.Join("; ", preview.Errors));
        Assert.True(plan.CanApply, string.Join("; ", plan.Errors));
        Assert.Equal((url, url), (Desktop(preview.Settings!, "proxyUrl"), Desktop(plan.Settings!, "proxyUrl")));
    }

    /// <summary>
    /// Ein Gerät, das den kaputten Wert schon hat (vor dem Fix übernommen), darf daran nicht hängen bleiben: Andere Werte
    /// kommen an, das Einstellungsfenster (<see cref="SyncImport.ApplyPolicy"/>) speichert weiter, und eine gültige Adresse löst ihn ab.
    /// </summary>
    [Fact]
    public void Ein_schon_gespeicherter_kaputter_Wert_sperrt_nichts()
    {
        var current = Current("C:\\x");

        var same = Provision("""{"schemaVersion":1,"language":"en","desktop":{"proxyUrl":"C:\\x"}}""", current);
        var edited = SettingsJson.Deserialize(SettingsJson.Serialize(current));
        edited.Language = "en";
        var window = SyncImport.ApplyPolicy(current, edited, new PolicySettings { Locked = ["stt.providerId"] });
        var repaired = Provision("""{"schemaVersion":1,"desktop":{"proxyUrl":"http://proxy.example:3128"}}""", current);

        Assert.Equal("en", same.Settings?.Language);
        Assert.Equal("en", window.Settings?.Language);
        Assert.Equal(Before, Desktop(repaired.Settings!, "proxyUrl"));
    }

    /// <summary>
    /// Hat der Nutzer die Vorgabe geändert, gilt seine Adresse weiter: Die ungültige Vorgabe ist dann nur eine Warnung, die
    /// übrigen Werte und Sperren der Datei kommen an, und seine Änderung bleibt als solche gemerkt.
    /// </summary>
    [Theory]
    [InlineData("C:\\x")]
    [InlineData("proxy.example:3128")]
    public void Ungueltige_Vorgabe_hinter_einer_Nutzer_Aenderung_ist_nur_eine_Warnung(string url)
    {
        var current = Current();
        current.Management.Overrides = ["desktop.proxyUrl"];

        var plan = Provision($$$"""
            {"schemaVersion":1,"language":"en","desktop":{"proxyUrl":{{{Json(url)}}} },
             "policy":{"levels":{"desktop.proxyUrl":"default","language":"fixed"} }}
            """, current);

        Assert.True(plan.CanApply, string.Join("; ", plan.Errors));
        Assert.StartsWith("desktop.proxyUrl:", Assert.Single(plan.Warnings), StringComparison.Ordinal);
        Assert.Equal(("en", Before), (plan.Settings!.Language, Desktop(plan.Settings, "proxyUrl")));
        Assert.True(plan.Policy.IsLocked("language"));
        Assert.Equal(["desktop.proxyUrl"], plan.Settings.Management.Overrides);
    }

    [Fact]
    public void Gesperrte_Adresse_bleibt_und_der_Rest_der_Datei_gilt()
    {
        var preview = SyncFixtures.Import("""{"language":"en","desktop":{"proxyUrl":"C:\\x"}}""", Current(), new PolicySettings { Locked = ["desktop.proxyUrl"] });

        Assert.Empty(preview.Errors);
        Assert.Equal(("en", Before), (preview.Settings!.Language, Desktop(preview.Settings, "proxyUrl")));
    }

    /// <summary>
    /// Die App geht bei einer kaputten Adresse über den System-Proxy: Schaltet eine Datei nur den Modus um, geht kein Key an
    /// ein neues Ziel und bleibt deshalb gespeichert.
    /// </summary>
    [Fact]
    public void Kaputte_gespeicherte_Adresse_ist_kein_neues_Ziel_fuer_Keys()
    {
        var preview = SyncFixtures.Import("""{"desktop":{"proxyMode":"manual"}}""", Current("C:\\x", "system"), storedKeys: [SecretNames.Stt]);

        Assert.True(preview.CanApply);
        Assert.Empty(preview.DroppedKeys);
    }
}
