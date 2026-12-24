using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.Core.Tests.Settings;

/// <summary>
/// Wechselt eine Datei nur den Anbieter, bleibt die gespeicherte Adresse stehen (Format, auch Android). Der Import nennt dann das
/// wirkliche Ziel, nur mit dem Host.
/// </summary>
public class KeptAddressTest
{
    private const string Own = "https://nutzer:geheim@speech.example.com:8443/pfad/v1?key=abc";

    private static WhisperLoomSettings OwnServer()
    {
        var s = new WhisperLoomSettings();
        s.Stt.ProviderId = "custom";
        s.Stt.BaseUrl = Own;
        return s;
    }

    private static IReadOnlyList<KeptAddress> Kept(string json, WhisperLoomSettings current)
    {
        var preview = SyncFixtures.Import(json, current);
        Assert.True(preview.CanApply, string.Join("; ", preview.Errors));
        return preview.KeptAddresses;
    }

    [Fact]
    public void Provider_alone_keeps_the_address_and_the_preview_names_only_the_host()
    {
        var preview = SyncFixtures.Import("""{"stt":{"providerId":"openai"}}""", OwnServer());

        Assert.Equal([new KeptAddress("stt", "openai", "speech.example.com")], preview.KeptAddresses);
        Assert.Equal(("openai", Own), (preview.Settings!.Stt.ProviderId, preview.Settings.Stt.BaseUrl)); // Datei unverändert gelesen
    }

    [Theory]
    [InlineData("""{"stt":{"providerId":"openai","baseUrl":""}}""")] // Adresse mit zurückgesetzt
    [InlineData("""{"stt":{"providerId":"openai","baseUrl":"https://api.openai.com/v1"}}""")]
    [InlineData("""{"stt":{"providerId":"custom","baseUrl":"https://anders.example/v1"}}""")] // nennt schon „neues Ziel für Diktate“
    [InlineData("""{"stt":{"model":"whisper-1"}}""")] // Ziel und Anbieter unverändert
    [InlineData("""{"stt":{"providerId":"custom"}}""")]
    [InlineData("""{"providers":{"custom":[{"id":"firma","name":"Firma","protocol":"openai","baseUrl":"https://ki.example/v1","models":["m-1"]}]},"stt":{"providerId":"custom:firma"}}""")]
    public void Nothing_to_name_when_the_target_follows_the_file(string json) => Assert.Empty(Kept(json, OwnServer()));

    [Fact]
    public void Saved_address_of_the_provider_itself_is_no_surprise()
    {
        var current = OwnServer();
        current.Stt.BaseUrl = "https://API.openai.com/v1/";

        Assert.Empty(Kept("""{"stt":{"providerId":"openai"}}""", current));
    }

    [Fact]
    public void Text_access_and_enabled_fallbacks_count_disabled_ones_do_not()
    {
        var current = new WhisperLoomSettings();
        current.Llm.ProviderId = "custom";
        current.Llm.BaseUrl = "https://text.example/v1";
        current.SttFallback.Enabled = true;
        current.SttFallback.ProviderId = "custom";
        current.SttFallback.BaseUrl = "https://ersatz.example/v1";
        current.LlmFallback.Enabled = false;
        current.LlmFallback.ProviderId = "custom";
        current.LlmFallback.BaseUrl = "https://aus.example/v1";

        var kept = Kept("""{"llm":{"providerId":"groq"},"sttFallback":{"providerId":"groq"},"llmFallback":{"providerId":"groq"}}""", current);

        Assert.Equal([new KeptAddress("sttFallback", "groq", "ersatz.example"), new KeptAddress("llm", "groq", "text.example")], kept);
    }

    [Fact]
    public void Text_access_that_now_inherits_the_kept_address_is_named_too()
    {
        // Bisher ging der Text zu OpenAI selbst; mit demselben Anbieter erbt er die stehen gebliebene Adresse der Erkennung.
        var current = OwnServer();
        current.Llm.ProviderId = "openai";

        var kept = Kept("""{"stt":{"providerId":"openai"}}""", current);

        Assert.Equal(["stt", "llm"], kept.Select(k => k.Section));
        Assert.All(kept, k => Assert.Equal("speech.example.com", k.Host));
    }

    [Fact]
    public void Fallback_switched_on_by_the_file_is_named_when_it_inherits_the_kept_address()
    {
        var kept = Kept("""{"stt":{"providerId":"openai"},"sttFallback":{"enabled":true,"providerId":"openai"}}""", OwnServer());

        Assert.Equal(["stt", "sttFallback"], kept.Select(k => k.Section));
    }

    [Fact]
    public void Fallback_switched_on_with_its_own_provider_and_address_is_no_surprise()
    {
        var current = OwnServer();
        (current.SttFallback.ProviderId, current.SttFallback.BaseUrl) = ("custom", "https://ersatz.example/v1");

        Assert.Empty(Kept("""{"sttFallback":{"enabled":true}}""", current));
    }

    [Fact]
    public void Zone_of_an_ipv6_address_is_left_out()
    {
        var current = OwnServer();
        current.Stt.BaseUrl = "https://[fe80::1%eth0]/v1";

        Assert.Equal("fe80::1", Assert.Single(Kept("""{"stt":{"providerId":"openai"}}""", current)).Host);
    }

    [Fact]
    public void Same_as_recognition_is_named_once()
    {
        var current = OwnServer();
        current.Llm.ProviderId = LlmSettings.Same;

        Assert.Equal("stt", Assert.Single(Kept("""{"stt":{"providerId":"openai"}}""", current)).Section);
    }

    [Fact]
    public void Host_with_foreign_letters_is_shown_in_ascii()
    {
        var current = OwnServer();
        current.Stt.BaseUrl = "https://\u0430pi.openai.com/v1"; // kyrillisches „а“, sieht aus wie api.openai.com

        Assert.StartsWith("xn--", Assert.Single(Kept("""{"stt":{"providerId":"openai"}}""", current)).Host, StringComparison.Ordinal);
    }
}
