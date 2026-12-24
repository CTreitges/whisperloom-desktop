using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.Core.Tests.Settings;

/// <summary>
/// Adressen, an denen .NET wirft, statt sie abzulehnen: <c>//\u202E</c> (<see cref="IndexOutOfRangeException"/> aus
/// <c>Uri.TryCreate</c>) und ein Name ohne DNS-Form (<see cref="UriFormatException"/> aus <c>Uri.IdnHost</c>). Beides beendete Vorschau
/// und <c>import</c> mit einem Absturz.
/// </summary>
public class UnparsableAddressTest
{
    public static TheoryData<string> Throwing => ["//\u202E", "///\u202E", "\\\\\u202E", "/\\\u200E", " //\u202E "];

    /// <summary>Breiter Doppelpunkt, breiter Schrägstrich, Bindestrich am Ende eines Namens mit Umlaut.</summary>
    public static TheoryData<string> WithoutDnsForm =>
        ["https://server\uFF1A8000/v1", "https://fremd\uFF0Fserver.example/v1", "https://b\u00FCro-.example/v1"];

    private static string Json(string text) => System.Text.Json.Nodes.JsonValue.Create(text).ToJsonString();

    private static WhisperLoomSettings With(string url) => new() { Stt = { ProviderId = "custom", BaseUrl = url } };

    [Theory]
    [MemberData(nameof(Throwing))]
    public void The_shared_check_says_no_instead_of_throwing(string address)
    {
        Assert.False(AbsoluteUri.TryCreate(address, out var uri));
        Assert.Null(uri);
        Assert.False(AbsoluteUri.TryCreate(null, out _));
        Assert.True(AbsoluteUri.TryCreate("https://stt.example/v1", out uri));
        Assert.Equal("stt.example", uri.Host);
    }

    [Theory]
    [MemberData(nameof(WithoutDnsForm))]
    public void A_name_that_cannot_be_called_is_no_address(string address)
    {
        Assert.False(AbsoluteUri.TryCreate(address, out var uri));
        Assert.Null(uri);
        Assert.Equal(ServerUrlCheck.MsgInvalid, ServerUrlCheck.CheckInput(address, ProviderCatalog.Custom)?.Message);
    }

    /// <summary>Frühere Versionen speicherten solche Namen: Eine Datei mit etwas anderem, auch von der Firma, kommt trotzdem an.</summary>
    [Theory]
    [MemberData(nameof(WithoutDnsForm))]
    public void A_stored_name_that_cannot_be_called_does_not_stop_other_changes(string address)
    {
        var stored = With(address);
        stored.Providers.Custom.Add(new CustomProvider { Id = "studio", Name = "Studio", BaseUrl = address });

        var preview = SyncFixtures.Import("""{"history":{"enabled":false}}""", stored);
        var plan = Provisioning.Plan(stored, SyncDocument.Parse("""{"schemaVersion":1,"history":{"enabled":false}}"""), []);

        Assert.True(preview.CanApply, string.Join("; ", preview.Errors));
        Assert.True(plan.CanApply, string.Join("; ", plan.Errors));
    }

    [Theory]
    [InlineData("https://b\u00FCro.example/v1")]
    [InlineData("http://mein_server:8000")]
    [InlineData("http://[fe80::1%255]:8000")]
    [InlineData("https://a-.example")]
    [InlineData("http://localhost")]
    public void Names_that_work_are_still_accepted(string address) => Assert.True(AbsoluteUri.TryCreate(address, out _));

    [Theory]
    [MemberData(nameof(Throwing))]
    public void A_file_with_such_a_server_address_is_rejected_with_a_message(string address)
    {
        var file = $$$"""{"schemaVersion":1,"stt":{"providerId":"custom","baseUrl":{{{Json(address)}}}}}""";

        var preview = SyncFixtures.Import(file, storedKeys: [SecretNames.Stt]);
        var plan = Provisioning.Plan(new WhisperLoomSettings(), SyncDocument.Parse(file), [SecretNames.Stt]);

        Assert.False(preview.CanApply);
        Assert.Equal(["stt.baseUrl: leer oder http(s)-URL"], preview.Errors);
        Assert.Contains("stt.baseUrl: leer oder http(s)-URL", plan.Errors);
    }

    [Theory]
    [MemberData(nameof(Throwing))]
    public void A_file_with_such_an_own_provider_is_rejected_with_a_message(string address)
    {
        var preview = SyncFixtures.Import(
            $$$"""{"providers":{"custom":[{"id":"studio","name":"Studio","protocol":"openai","baseUrl":{{{Json(address)}}}}]}}""");

        Assert.False(preview.CanApply);
        Assert.Equal(["providers.custom[0].baseUrl: http(s)-URL"], preview.Errors);
    }

    /// <summary>Von Hand kaputt geänderte Einstellungen: Eine Datei mit einer brauchbaren Adresse repariert sie.</summary>
    [Fact]
    public void A_stored_address_of_this_kind_can_be_replaced_by_a_file()
    {
        var preview = SyncFixtures.Import("""{"stt":{"baseUrl":"https://stt.example/v1"}}""", With("//\u202E"), storedKeys: [SecretNames.Stt]);

        Assert.True(preview.CanApply, string.Join("; ", preview.Errors));
        Assert.Contains("https://stt.example", preview.DictationTargets);
    }

    /// <summary>
    /// Der breite Schrägstrich <c>\uFF0F</c> ist in der Adresse erlaubt, der Name lässt sich aber nicht in ASCII umwandeln. Der Hinweis auf
    /// die Adresse, die stehen bleibt, geht dabei nicht verloren.
    /// </summary>
    [Fact]
    public void A_kept_address_without_a_dns_name_is_still_named()
    {
        var preview = SyncFixtures.Import("""{"stt":{"providerId":"openai"}}""", With("https://fremd\uFF0Fserver.example/v1"));

        Assert.True(preview.CanApply, string.Join("; ", preview.Errors));
        var kept = Assert.Single(preview.KeptAddresses, k => k.Section == "stt");
        Assert.StartsWith("fremd%", kept.Host, StringComparison.Ordinal);
        Assert.EndsWith("server.example", kept.Host, StringComparison.Ordinal);
    }
}
