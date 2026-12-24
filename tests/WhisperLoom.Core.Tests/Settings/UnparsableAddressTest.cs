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
