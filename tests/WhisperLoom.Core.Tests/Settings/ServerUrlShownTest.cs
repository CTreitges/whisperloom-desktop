using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.Core.Tests.Settings;

/// <summary>Eine Server-Adresse (<c>baseUrl</c>) steht in Änderungsliste und Meldungen ohne Nutzer, Passwort und Abfrage; Host und Port bleiben.</summary>
public class ServerUrlShownTest
{
    private const string Other = "https://anderer.example/v1";

    /// <summary>Adresse und was die Liste zeigt.</summary>
    public static TheoryData<string, string> Cases => new()
    {
        { "https://anna:geheim@stt.example:8443/v1", "https://***@stt.example:8443/v1" },
        { "https://geheim@stt.example/v1", "https://***@stt.example/v1" },
        { "https://stt.example/v1?key=geheim", "https://stt.example/v1?***" },
        { "https://stt.example/v1#geheim", "https://stt.example/v1?***" },
        { "https://anna:geheim@stt.example/v1?key=geheim#geheim", "https://***@stt.example/v1?***" },
        { "https://anna:geheim@[2001:db8::1]:8443/v1", "https://***@[2001:db8::1]:8443/v1" },
        // Hier ist „stt.example“ der Host, der Rest des Passworts steht im Pfad.
        { "https://stt.example:1234/geheim@host/v1", "https://stt.example:1234/***" },
        { "https://stt.example:1234/geheim%40host/v1", "https://stt.example:1234/***" },
        { "https://stt.example:1234/geheim?x@host/v1", "https://stt.example:1234/***?***" },
        { "https://stt.example:1234/geheim#x@host/v1", "https://stt.example:1234/***?***" },
        // Nichts zu verbergen: zeichengleich wie gespeichert.
        { "https://stt.example/v1", "https://stt.example/v1" },
        { "https://STT.example:443/v1/", "https://STT.example:443/v1/" },
        { "", "" },
        // Keine nutzbare Adresse: Was davon Host und was Passwort ist, bleibt offen.
        { "https://anna:geheim@stt.example:99999/v1", "***" },
        { "anna:geheim@stt.example", "***" },
        { "geheim", "***" },
    };

    private static WhisperLoomSettings With(string url) => new() { Stt = { ProviderId = "custom", BaseUrl = url } };

    private static string Json(string text) => System.Text.Json.Nodes.JsonValue.Create(text).ToJsonString();

    private static string File(string url) => """{"schemaVersion":1,"stt":{"providerId":"custom","baseUrl":URL}}""".Replace("URL", Json(url), StringComparison.Ordinal);

    private static SettingsChange Row(ImportPreview preview, string path = "stt.baseUrl") => Assert.Single(preview.Changes, c => c.Path == path);

    private static ImportPreview Preview(WhisperLoomSettings current, string json, PolicySettings? policy = null) =>
        SyncImport.Preview(current, SyncDocument.Parse(json), policy ?? PolicySettings.None, [SecretNames.Stt]);

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_list_shows_the_target_without_credentials(string url, string shown)
    {
        Assert.Equal(Json(shown), Row(Preview(With(Other), File(url))).New);
        Assert.Equal(Json(shown), Row(Preview(With(url), File(Other))).Old);
    }

    [Fact]
    public void A_locked_address_is_shown_the_same_way()
    {
        var policy = new PolicySettings { Locked = ["stt.baseUrl"] };

        var row = Row(Preview(With("https://anna:geheim@stt.example/v1"), File("https://anna:geheim@neu.example/v1"), policy));

        Assert.Equal((true, Json("https://***@stt.example/v1"), Json("https://***@neu.example/v1")), (row.Locked, row.Old, row.New));
    }

    /// <summary>An diesem Text scheitert .NET selbst (<c>Uri.TryCreate</c> wirft). Die gesperrte Zeile steht trotzdem da.</summary>
    [Fact]
    public void A_locked_address_dotnet_cannot_parse_does_not_stop_the_preview()
    {
        var policy = new PolicySettings { Locked = ["stt.baseUrl"] };

        var preview = Preview(With(Other), File("///\u202E"), policy);

        Assert.Equal((true, Json(Other), Json("***")), (Row(preview).Locked, Row(preview).Old, Row(preview).New));
        Assert.True(preview.CanApply);
    }

    [Fact]
    public void A_locked_address_with_a_wrong_type_is_not_shown()
    {
        var policy = new PolicySettings { Locked = ["stt.baseUrl"] };

        var row = Row(Preview(With(Other), """{"stt":{"baseUrl":["https://anna:geheim@stt.example/v1"]}}""", policy));

        Assert.Equal((true, "…"), (row.Locked, row.New));
    }

    /// <summary>Eigene Anbieter stehen als ganze Liste in einer Zeile.</summary>
    [Fact]
    public void Addresses_of_own_providers_are_shown_the_same_way()
    {
        var preview = Preview(new WhisperLoomSettings(),
            """{"providers":{"custom":[{"id":"studio","name":"Studio","protocol":"openai","baseUrl":"https://anna:geheim@stt.example:8443/v1?key=geheim"}]}}""");

        var shown = Row(preview, "providers.custom").New!;
        Assert.Contains("\"https://***@stt.example:8443/v1?***\"", shown, StringComparison.Ordinal);
        Assert.Contains("\"Studio\"", shown, StringComparison.Ordinal);
        Assert.DoesNotContain("geheim", shown, StringComparison.Ordinal);
        // Nur die Anzeige: Übernommen wird die ganze Adresse.
        Assert.Equal("https://anna:geheim@stt.example:8443/v1?key=geheim", Assert.Single(preview.Settings!.Providers.Custom).BaseUrl);
    }

    /// <summary>Freigabeliste der IT: Die Meldung nennt das fremde Ziel, auch wenn die Adresse nicht lesbar ist.</summary>
    [Theory]
    [InlineData("https://anna:geheim@stt.example:8443/v1", "https://stt.example:8443")]
    [InlineData("https://anna:geheim@stt.example:99999/v1", "***")]
    public void The_message_about_a_server_that_is_not_allowed_names_no_credentials(string url, string shown)
    {
        var policy = new PolicySettings { AllowedProviders = ["openai"] };

        var preview = Preview(new WhisperLoomSettings(), File(url).Replace("custom", "openai", StringComparison.Ordinal), policy);

        Assert.Contains(preview.Errors, e => e.EndsWith($"freigegeben ({shown})", StringComparison.Ordinal));
        Assert.DoesNotContain("geheim", string.Join('\n', preview.Errors), StringComparison.Ordinal);
    }
}
