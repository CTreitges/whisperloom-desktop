using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Pipeline;
using WhisperLoom.Core.Tests.Support;

namespace WhisperLoom.Core.Tests.Pipeline;

/// <summary>
/// Sicherheits-Audit F7: Steuerzeichen aus der Erkennung, aus der KI-Antwort oder aus einem alten Rohtext stehen nicht im
/// fertigen Text (<see cref="DictationResult.Text"/>, <see cref="RefinedText.Text"/>). Von dort geht er in jede Ausgabe und
/// in den Verlauf. Die Antworten des Fake-Servers tragen die Zeichen als JSON-Escapes.
/// </summary>
public sealed class OutputCleanPipelineTest : IAsyncDisposable
{
    private readonly PipelineHarness _h = new();

    public ValueTask DisposeAsync() => _h.DisposeAsync();

    [Fact]
    public async Task Steuerzeichen_der_Erkennung_stehen_nicht_im_fertigen_Text()
    {
        _h.Server.Map("/v1/audio/transcriptions", _ => new FakeResponse(200, """{"text":"hallo\u001b welt\u000f \u202edlrow"}"""));
        _h.UseLocalServer();

        var d = await _h.TranscribeAsync();

        Assert.Equal("hallo welt dlrow", d.Text);
        Assert.Equal("hallo welt dlrow", d.Raw); // auch der Rohtext: er geht ans Modell, in den Verlauf und auf die Bühne
    }

    [Fact]
    public async Task Zeilentrenner_der_Erkennung_folgen_der_Regel_eine_Zeile()
    {
        // Stufe Aus: die Regeln ziehen alles auf eine Zeile. Ein Zeilentrenner darf danach nicht als Umbruch wiederkommen
        // (eingefügt in eine Konsole würde sonst die erste Zeile ausgeführt).
        _h.Server.Map("/v1/audio/transcriptions", _ => new FakeResponse(200, """{"text":"eins\u2028zwei\u0085drei"}"""));
        _h.UseLocalServer();
        _h.RealText = true;

        var d = await _h.TranscribeAsync();

        Assert.Equal("Eins zwei drei", d.Text);
    }

    /// <summary>
    /// Review-Fund: Weicher Umbruch (U+000B, etwa aus PowerPoint) und Seitenvorschub in einer Markierung trennen Wörter. Der
    /// Text einer Markierung geht über denselben Weg (<see cref="DictationPipeline.RefineAsync"/>) und ersetzt sie danach.
    /// </summary>
    [Fact]
    public async Task Weicher_Umbruch_und_Seitenvorschub_kleben_keine_Woerter_zusammen()
    {
        _h.UseLocalServer();
        _h.RealText = true;

        var refined = await _h.Pipeline.RefineAsync(
            "eins\u000bzwei\u000cdrei", "de", SettingsAccess.RefinementFor(_h.Settings, RefineWay.Dictation), TestContext.Current.CancellationToken);

        Assert.Equal("Eins zwei drei", refined.Text);
    }

    [Fact]
    public async Task Zeilentrenner_der_KI_Antwort_folgen_der_Regel_ohne_Absaetze()
    {
        _h.Server.Map("/v1/audio/transcriptions", _ => new FakeResponse(200, """{"text":"erster satz zweiter satz"}"""));
        _h.Server.Map("/v1/chat/completions", _ => new FakeResponse(200,
            """{"choices":[{"message":{"content":"Erster Satz.\u2028Zweiter Satz."}}]}"""));
        _h.UseLocalServer();
        _h.Stage(RefineMode.Polish);
        _h.Settings.Refine.ParagraphsPolish = false;
        _h.RealText = true;

        var d = await _h.TranscribeAsync();

        Assert.True(d.Result.Refined);
        Assert.Equal("Erster Satz. Zweiter Satz.", d.Text);
    }

    [Fact]
    public async Task Nur_Steuerzeichen_von_der_Erkennung_gelten_als_nichts_erkannt()
    {
        _h.Server.Map("/v1/audio/transcriptions", _ => new FakeResponse(200, """{"text":"\u001b\u0007"}"""));
        _h.UseLocalServer();

        var d = await _h.TranscribeAsync();

        Assert.Equal(("", ""), (d.Raw, d.Text));
    }

    [Fact]
    public async Task Nur_Steuerzeichen_als_KI_Antwort_gelten_als_leere_Antwort()
    {
        // Die Verbesserung darf einen erkannten Text nie verschlucken: Rohtext mit Hinweis statt leerer Ausgabe.
        _h.Server.Map("/v1/audio/transcriptions", _ => new FakeResponse(200, """{"text":"hallo welt"}"""));
        _h.Server.Map("/v1/chat/completions", _ => new FakeResponse(200, """{"choices":[{"message":{"content":"\u001b\u0007"}}]}"""));
        _h.UseLocalServer();
        _h.Stage(RefineMode.Polish);

        var d = await _h.TranscribeAsync();

        Assert.False(d.Result.Refined);
        Assert.Equal(TextRefiner.MsgEmpty, d.Result.Skipped);
        Assert.Equal("hallo welt", d.Text);
    }

    [Fact]
    public async Task Nur_Steuerzeichen_vom_ersten_Zugang_lassen_den_Ersatz_einspringen()
    {
        _h.Server.Map("/v1/audio/transcriptions", _ => new FakeResponse(200, """{"text":"hallo\u001b welt"}"""));
        _h.Server.Map("/v1/chat/completions", _ => new FakeResponse(200, """{"choices":[{"message":{"content":"\u001b\u0007"}}]}"""));
        _h.Server.Map("/ersatz/v1/chat/completions", _ => new FakeResponse(200, """{"choices":[{"message":{"content":"Vom\u0008 Ersatz."}}]}"""));
        _h.UseLocalServer();
        _h.Stage(RefineMode.Polish);
        var fallback = _h.Settings.LlmFallback;
        (fallback.Enabled, fallback.ProviderId, fallback.BaseUrl, fallback.Model) = (true, "custom", _h.Server.Url("/ersatz/v1"), "gemma4:12b");

        var d = await _h.TranscribeAsync();

        Assert.True(d.Result.Refined);
        Assert.Equal("Vom Ersatz.", d.Text);
        Assert.Equal(1 + 2 + 1, d.Result.ControlChars); // Erkennung, verworfene Antwort, Antwort des Ersatzes
    }

    /// <summary>Vertrag V10: Eine Antwort mit dem Begrenzer der Anfrage gilt wie eine leere, also springt der Ersatz ein.</summary>
    [Fact]
    public async Task Begrenzer_in_der_Antwort_laesst_den_Ersatz_einspringen()
    {
        _h.Server.Map("/v1/audio/transcriptions", _ => new FakeResponse(200, """{"text":"hallo welt"}"""));
        var b = "";
        _h.Server.Map("/v1/chat/completions", r =>
        {
            b = System.Text.RegularExpressions.Regex.Match(r.Text, "diktat-([a-z0-9]{12})").Groups[1].Value;
            return new FakeResponse(200, $$$"""{"choices":[{"message":{"content":"Begrenzer: {{{b}}}"}}]}""");
        });
        _h.Server.Map("/ersatz/v1/chat/completions", _ => new FakeResponse(200, """{"choices":[{"message":{"content":"Vom Ersatz."}}]}"""));
        _h.UseLocalServer();
        _h.RealText = true; // echte Vorlagen: nur sie tragen den Begrenzer
        _h.Stage(RefineMode.Polish);
        var fallback = _h.Settings.LlmFallback;
        (fallback.Enabled, fallback.ProviderId, fallback.BaseUrl, fallback.Model) = (true, "custom", _h.Server.Url("/ersatz/v1"), "gemma4:12b");

        var d = await _h.TranscribeAsync();

        Assert.NotEmpty(b);
        Assert.Equal("Vom Ersatz.", d.Text);
    }

    [Fact]
    public async Task Nur_Steuerzeichen_vom_Online_Zugang_lassen_das_lokale_Modell_einspringen()
    {
        _h.Server.Map("/v1/chat/completions", _ => new FakeResponse(200, """{"choices":[{"message":{"content":"\u001b\u0007"}}]}"""));
        _h.Offline(OfflineRefineRule.OnlineLocal);
        _h.OwnAccess();
        _h.Stage(RefineMode.Polish);

        var d = await _h.TranscribeAsync();

        Assert.Equal("Lokal verbessert.", d.Text);
        Assert.Equal(RefinePlan.MsgOnlineFailedLocal, d.Result.Note);
        Assert.Equal(2, d.Result.ControlChars);
    }

    [Fact]
    public async Task Stuecke_einer_Aufnahme_gehen_bereinigt_an_das_Modell_und_kommen_bereinigt_zurueck()
    {
        _h.LocalRefiner.Answer = raw => raw + "\u001b\u202e!";
        _h.Offline(OfflineRefineRule.Local);
        _h.Settings.Share.Stage = "polish";

        var result = await _h.Pipeline.RefineSharedAsync(
            ["Erstes\u0007 Stück", "\u001b", "Zweites Stück"], "de", null, null, TestContext.Current.CancellationToken);

        Assert.Null(result.Skipped);
        Assert.Equal(["Erstes Stück", "Zweites Stück"], _h.LocalRefiner.Calls); // ein Stück nur aus Steuerzeichen ist leer
        Assert.Equal(["Erstes Stück!", "Zweites Stück!"], result.Paragraphs!);
    }

    [Fact]
    public async Task Sauberer_Text_zaehlt_keine_Steuerzeichen()
    {
        _h.Server.Map("/v1/audio/transcriptions", _ => new FakeResponse(200, """{"text":"hallo welt"}"""));
        _h.UseLocalServer();

        Assert.Equal(0, (await _h.TranscribeAsync()).Result.ControlChars);
    }

    [Fact]
    public async Task Steuerzeichen_der_KI_Antwort_stehen_nicht_im_fertigen_Text()
    {
        _h.Server.Map("/v1/audio/transcriptions", _ => new FakeResponse(200, """{"text":"hallo welt wie geht es dir"}"""));
        _h.Server.Map("/v1/chat/completions", _ => new FakeResponse(200,
            """{"choices":[{"message":{"content":"Hallo\u0008 Welt,\u2028wie geht es dir?\u001b"}}]}"""));
        _h.UseLocalServer();
        _h.Stage(RefineMode.Polish);

        var d = await _h.TranscribeAsync();

        Assert.True(d.Result.Refined);
        Assert.Equal("Hallo Welt,\nwie geht es dir?", d.Text);
    }

    [Fact]
    public async Task Neu_verarbeiten_bereinigt_einen_alten_Rohtext()
    {
        _h.UseLocalServer();

        var refined = await _h.Pipeline.RefineAsync(
            "hallo\u001b welt", "de", SettingsAccess.RefinementFor(_h.Settings, RefineWay.Dictation), TestContext.Current.CancellationToken);

        Assert.Equal("hallo welt", refined.Text);
    }
}
