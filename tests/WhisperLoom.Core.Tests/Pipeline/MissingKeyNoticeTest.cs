using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Pipeline;
using WhisperLoom.Core.Tests.Support;

namespace WhisperLoom.Core.Tests.Pipeline;

/// <summary>
/// Der Key der Erkennung geht nicht an einen anderen Server (Kompass-Füllliste Nr. 185). Fällt die Textverbesserung deshalb aus, nennt
/// das Ergebnis den Grund. Erkennung und Text laufen auf zwei Fake-Servern, beide als „OpenAI“.
/// </summary>
public sealed class MissingKeyNoticeTest : IAsyncLifetime
{
    private readonly PipelineHarness _h = new();
    private readonly FakeServer _text = new();
    private readonly List<string?> _auth = [];
    private int _status = 401;

    public ValueTask InitializeAsync()
    {
        _h.Server.Map("/v1/audio/transcriptions", _ => new FakeResponse(200, """{"text":"hallo welt"}"""));
        _text.Map("/v1/chat/completions", r =>
        {
            _auth.Add(r.Header("Authorization"));
            return _status == 200
                ? new FakeResponse(200, """{"choices":[{"message":{"content":"Hallo Welt."}}]}""")
                : new FakeResponse(_status, """{"error":{"message":"abgelehnt"}}""");
        });
        _h.Stage(RefineMode.Polish);
        _h.Online();
        var s = _h.Settings;
        (s.Stt.ProviderId, s.Stt.BaseUrl) = (ProviderCatalog.OpenAiId, _h.V1);
        (s.Llm.ProviderId, s.Llm.BaseUrl) = (ProviderCatalog.OpenAiId, _text.Url("/v1"));
        _h.Secrets.Set(SecretNames.Stt, Keys.K1);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await _text.DisposeAsync();
        await _h.DisposeAsync();
    }

    [Theory]
    [InlineData(401, RefineNotice.RawNoKey)]
    [InlineData(403, RefineNotice.RawNoKey)]
    [InlineData(500, RefineNotice.RawOnly)] // anderer Grund
    [InlineData(200, RefineNotice.None)] // der Server braucht keinen Key
    public async Task A_server_that_refuses_the_call_without_a_key_is_named(int status, RefineNotice expected)
    {
        _status = status;

        var result = (await _h.TranscribeAsync()).Result;

        Assert.Equal(expected, result.Notice);
        Assert.DoesNotContain(_auth, a => a?.Contains(Keys.K1, StringComparison.Ordinal) == true);
        Assert.NotEmpty(_auth);
    }

    [Fact]
    public async Task A_refused_own_key_is_not_a_missing_one()
    {
        _h.Secrets.Set(SecretNames.Llm, Keys.K2);

        Assert.Equal(RefineNotice.RawOnly, (await _h.TranscribeAsync()).Result.Notice);
    }

    /// <summary>Scheitert auch der Ersatz, zählt die Antwort des KI-Zugangs.</summary>
    [Fact]
    public async Task With_a_failing_fallback_the_missing_key_is_still_named()
    {
        var f = _h.Settings.LlmFallback;
        (f.Enabled, f.ProviderId, f.BaseUrl, f.Model) = (true, "custom", _text.Url("/ersatz/v1"), "m");
        _text.Map("/ersatz/v1/chat/completions", _ => new FakeResponse(500, "{}"));

        Assert.Equal(RefineNotice.RawNoKey, (await _h.TranscribeAsync()).Result.Notice);
    }

    /// <summary>Lokal erkannt, „Online, sonst ohne KI“: Ohne Key geht keine Anfrage hinaus, der Hinweis kommt trotzdem.</summary>
    [Theory]
    [InlineData(true, RefineNotice.RawNoKey, RefinePlan.MsgNoKey)]
    [InlineData(false, RefineNotice.None, null)] // nie ein Key da: „Überspringen“ ist so gewollt
    public async Task With_local_recognition_the_silent_skip_gets_a_reason(bool sttKey, RefineNotice expected, string? skipped)
    {
        _h.Offline(OfflineRefineRule.Skip);
        if (!sttKey)
        {
            await _h.Secrets.DeleteAsync(SecretNames.Stt, TestContext.Current.CancellationToken);
        }

        var result = (await _h.TranscribeAsync()).Result;

        Assert.Equal((expected, skipped), (result.Notice, result.Skipped));
        Assert.Empty(_auth);
    }

    /// <summary>„Online, sonst lokal“ wollte den Online-Zugang: Ohne Textmodell zählt der fehlende Key. „Lokal“ fragt ihn nie.</summary>
    [Theory]
    [InlineData(OfflineRefineRule.OnlineLocal, false, RefineNotice.RawNoKey, RefinePlan.MsgNoKey)]
    [InlineData(OfflineRefineRule.OnlineLocal, true, RefineNotice.None, null)]
    [InlineData(OfflineRefineRule.Local, false, RefineNotice.RawOnly, RefinePlan.MsgLocalMissing)]
    public async Task With_local_recognition_the_rule_decides(OfflineRefineRule rule, bool model, RefineNotice expected, string? skipped)
    {
        _h.Offline(rule);
        _h.LocalRefiner.Ready = model;

        var result = (await _h.TranscribeAsync()).Result;

        Assert.Equal((expected, skipped), (result.Notice, result.Skipped));
        Assert.Empty(_auth);
    }

    /// <summary>Ohne Netz ist das der Grund, auch wenn der Key fehlt.</summary>
    [Fact]
    public async Task Without_a_network_the_network_is_named()
    {
        _h.NetworkOverride = (_, _) => false;

        Assert.Equal(RefinePlan.MsgNoNet, (await _h.TranscribeAsync()).Result.Skipped);
    }

    [Fact]
    public async Task Without_a_mode_there_is_no_notice()
    {
        _h.Offline(OfflineRefineRule.Skip);
        _h.Stage(RefineMode.Off);

        Assert.Equal(RefineNotice.None, (await _h.TranscribeAsync()).Result.Notice);
    }
}
