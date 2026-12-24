using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.Core.Tests.Settings;

/// <summary>Was die Änderungsliste zeigt, wenn eine Adresse an der falschen Stelle steht oder sich nur ihr verdeckter Teil ändert.</summary>
public class ImportShownValuesTest
{
    private const string Secret = "https://anna:geheim@stt.example/v1?key=geheim";

    private static WhisperLoomSettings With(string url) => new() { Stt = { ProviderId = "custom", BaseUrl = url } };

    /// <summary>Text an der Stelle eines Abschnitts oder einer Liste ist ein falscher Typ. Gesperrt steht er als Zeile da, nie im Wortlaut.</summary>
    [Theory]
    [InlineData("""{"stt":"URL"}""", "stt", "stt.baseUrl", "…")]
    [InlineData("""{"providers":"URL"}""", "providers", "providers.custom", "…")]
    [InlineData("""{"providers":{"custom":"URL"}}""", "providers.custom", "providers.custom", "…")]
    [InlineData("""{"providers":{"custom":["URL"]}}""", "providers.custom", "providers.custom", """["***"]""")]
    [InlineData("""{"providers":{"custom":["anna:geheim@stt.example"]}}""", "providers.custom", "providers.custom", """["***"]""")]
    [InlineData("""{"stt":["URL"]}""", "stt", "stt.baseUrl", "…")]
    [InlineData("""{"refine":{"customModes":["URL"]}}""", "refine.customModes", "refine.customModes", """["***"]""")]
    [InlineData("""{"local":"URL"}""", "local", "local", "…")]
    [InlineData("""{"desktop":"URL"}""", "desktop", "desktop", "…")]
    [InlineData("""{"providers":{"custom":{"a":"URL"}}}""", "providers.custom", "providers.custom", null)]
    public void An_address_in_place_of_a_section_is_not_spelled_out(string file, string path, string locked, string? shown)
    {
        var preview = SyncFixtures.Import(file.Replace("URL", Secret, StringComparison.Ordinal), policy: new PolicySettings { Locked = [locked] });

        var row = Assert.Single(preview.Changes, c => c.Path == path);
        Assert.Equal((true, shown), (row.Locked, row.New));
        Assert.DoesNotContain("geheim", string.Join('\n', preview.Changes), StringComparison.Ordinal);
    }

    /// <summary>Ein gewöhnlicher Wert in einer gesperrten Zeile bleibt lesbar.</summary>
    [Fact]
    public void A_locked_value_of_the_right_kind_stays_readable()
    {
        var preview = SyncFixtures.Import("""{"stt":{"model":"m9"}}""", policy: new PolicySettings { Locked = ["stt.model"] });

        Assert.Equal("\"m9\"", Assert.Single(preview.Changes, c => c.Path == "stt.model").New);
    }

    /// <summary>Ein Listentext wird nicht verdeckt, nur weil <c>://</c> darin steht: Sonst versteckte eine Datei, was sie ändert.</summary>
    [Fact]
    public void Words_in_a_list_stay_readable()
    {
        var preview = SyncFixtures.Import("""{"polish":{"customFillers":["also ://", "https://a.example/?x=1"]}}""");

        var row = Assert.Single(preview.Changes, c => c.Path.EndsWith("customFillers", StringComparison.Ordinal));
        Assert.Equal("""["also ://","https://a.example/?x=1"]""", row.New);
    }

    [Theory]
    [InlineData("https://anna:geheim@stt.example/v1", "https://anna:anders@stt.example/v1", true)]
    [InlineData("https://stt.example/v1?key=geheim", "https://stt.example/v1?key=anders", true)]
    [InlineData("https://stt.example/v1", "https://anna:geheim@stt.example/v1", false)]
    [InlineData("https://stt.example/v1", "https://neu.example/v1", false)]
    public void A_difference_only_in_the_hidden_part_is_marked(string stored, string incoming, bool hidden)
    {
        var file = $$$"""{"stt":{"baseUrl":"{{{incoming}}}"}}""";
        foreach (var locked in new[] { false, true })
        {
            var preview = SyncFixtures.Import(file, With(stored), new PolicySettings { Locked = locked ? ["stt.baseUrl"] : [] });

            var row = Assert.Single(preview.Changes, c => c.Path == "stt.baseUrl");
            Assert.Equal((locked, hidden, hidden), (row.Locked, row.HiddenDiffers, row.Old == row.New));
        }
    }

    [Fact]
    public void The_mark_also_covers_the_proxy_and_lists()
    {
        var current = SettingsJson.Deserialize("""
            {"desktop":{"proxyMode":"manual","proxyUrl":"http://a:b@proxy.example:3128"},
             "providers":{"custom":[{"id":"studio","name":"Studio","protocol":"openai","baseUrl":"https://a:b@stt.example/v1"}]}}
            """);

        var preview = SyncFixtures.Import("""
            {"desktop":{"proxyUrl":"http://a:c@proxy.example:3128"},
             "providers":{"custom":[{"id":"studio","name":"Studio","protocol":"openai","baseUrl":"https://a:c@stt.example/v1"}]}}
            """, current);

        Assert.True(Assert.Single(preview.Changes, c => c.Path == "desktop.proxyUrl").HiddenDiffers);
        Assert.True(Assert.Single(preview.Changes, c => c.Path == "providers.custom").HiddenDiffers);
    }

    /// <summary>Wird die Datei abgelehnt, ist auch kein „Enter danach“ ausgeschaltet worden.</summary>
    [Theory]
    [InlineData("\"stt\":{\"providerId\":\"gibt-es-nicht\"}")]
    [InlineData("\"history\":{\"size\":\"viel\"}")]
    public void A_rejected_file_reports_no_disabled_enter(string wrong)
    {
        const string enter = "\"output\":{\"pressEnter\":true}";
        Assert.NotEmpty(SyncFixtures.Import($"{{{enter}}}").EnterDisabled);

        var preview = SyncFixtures.Import($"{{{enter},{wrong}}}");

        Assert.False(preview.CanApply);
        Assert.Empty(preview.EnterDisabled);
    }

    /// <summary>Dasselbe, wenn der Import nur an einem Key der IT scheitert, den er umlenken würde.</summary>
    [Fact]
    public void A_file_that_would_redirect_a_fixed_key_reports_no_disabled_enter()
    {
        var current = new WhisperLoomSettings { Stt = { ProviderId = "groq" } };

        var preview = SyncFixtures.Import("""{"stt":{"providerId":"openai"},"output":{"pressEnter":true}}""", current,
            new PolicySettings { Locked = ["secrets.stt"] }, [SecretNames.Stt]);

        Assert.Contains(preview.Errors, e => e.StartsWith("secrets.stt:", StringComparison.Ordinal));
        Assert.Empty(preview.EnterDisabled);
    }
}
