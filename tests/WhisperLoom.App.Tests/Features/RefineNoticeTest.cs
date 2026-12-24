using Avalonia.Headless.XUnit;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Features.History;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Output;
using WhisperLoom.App.Services;
using WhisperLoom.App.Platform.Windows.Input;
using WhisperLoom.App.Platform.Windows.Overlay;
using WhisperLoom.App.Platform.Windows.TextOutput;
using WhisperLoom.App.Tests.Windows;
using WhisperLoom.App.ViewModels;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Output;
using WhisperLoom.Core.Testing;

namespace WhisperLoom.App.Tests.Features;

/// <summary>
/// Kompass 01a2a777: Fällt die Textverbesserung aus oder ändert sie nichts, sagt die App das auf jedem Weg; Bühne und Verlauf
/// schreiben dann nicht „KI“ an den Rohtext.
/// </summary>
public sealed class RefineNoticeTest : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wl-notice-" + Guid.NewGuid().ToString("N"));

    public RefineNoticeTest() => Loc.Instance.SetLanguage("de");

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private static WhisperLoomSettings Polish() => new() { Refine = { Stage = "polish" } };

    private static void Set(FakeDictationPipeline pipeline, RefineNotice notice)
    {
        pipeline.Failure = notice switch
        {
            RefineNotice.RawOnly => FakeFailure.Refine,
            RefineNotice.RawNoKey => FakeFailure.RefineNoKey,
            _ => FakeFailure.None,
        };
        pipeline.Unchanged = notice == RefineNotice.Unchanged;
    }

    /// <summary>Linux sowie Tray und Befehlszeile unter Windows: Der Text liegt in der Zwischenablage, ein Hinweis sagt beides.</summary>
    [AvaloniaTheory]
    [InlineData(RefineNotice.None, "Kopiert – Strg+V")]
    [InlineData(RefineNotice.RawOnly, "Ohne KI kopiert – Strg+V. Textverbesserung ausgefallen")]
    [InlineData(RefineNotice.RawNoKey, "Ohne KI kopiert – Strg+V. Der Key für den KI-Anbieter fehlt. Prüfe Adresse und Key unter Einstellungen › Text.")]
    [InlineData(RefineNotice.Unchanged, "Kopiert – Strg+V. KI: nichts zu ändern")]
    public async Task Without_inserting_the_copied_hint_says_so(RefineNotice notice, string expected)
    {
        Directory.CreateDirectory(_dir);
        new SettingsStore(_dir).Save(Polish());
        var pipeline = new FakeDictationPipeline();
        Set(pipeline, notice);
        AppHost? host = null;
        var output = new HintingOutputSink(new CaptureSink(), () => new OutputSettings(), hint => host!.OnHint(hint));
        host = new AppHost(new AppOptions(_dir), new MemorySecretStore(), _ => pipeline, new FakeRecorder(), output);
        Loc.Instance.SetLanguage("de"); // der Host stellt die Sprache des Systems ein
        var shown = new List<string>();
        host.HintPresenter = (hint, refine) => shown.Add(Loc.Instance[OutputHints.Key(hint, refine)]);

        host.Controller.Start();
        await host.Controller.StopAsync();
        Assert.Equal([expected], shown);

        // Danach kopiert jemand etwas anderes: Mit dem Diktat hat das nichts zu tun.
        await output.WriteAsync("Text", CancellationToken.None);
        Assert.Equal([expected, "Kopiert – Strg+V"], shown);
    }

    /// <summary>Tastenkürzel unter Windows, eingefügt oder nur kopiert (das Ziel nimmt nichts an).</summary>
    [AvaloniaTheory]
    [InlineData(RefineNotice.RawOnly, false, "Ohne KI eingefügt – Textverbesserung ausgefallen")]
    [InlineData(RefineNotice.RawOnly, true, "Ohne KI kopiert – Strg+V. Textverbesserung ausgefallen")]
    [InlineData(RefineNotice.RawNoKey, false, "Ohne KI eingefügt – der Key für den KI-Anbieter fehlt. Prüfe Adresse und Key unter Einstellungen › Text.")]
    [InlineData(RefineNotice.RawNoKey, true, "Ohne KI kopiert – Strg+V. Der Key für den KI-Anbieter fehlt. Prüfe Adresse und Key unter Einstellungen › Text.")]
    [InlineData(RefineNotice.Unchanged, false, "KI: nichts zu ändern")]
    [InlineData(RefineNotice.Unchanged, true, "Kopiert – Strg+V. KI: nichts zu ändern")]
    public async Task With_a_shortcut_the_hint_comes_even_if_the_text_was_only_copied(RefineNotice notice, bool rejected, string expected)
    {
        var (f, rig, flow, ui) = Flow();
        using var _ = f;
        rig.Keys.Reject = rejected;
        Set(f.Pipeline, notice);

        await flow.HandleAsync(HotkeyAction.HoldStart);
        await flow.HandleAsync(HotkeyAction.HoldEnd);

        Assert.Equal(expected, ui.Hints[^1].Message);
    }

    /// <summary>„Erneut senden“ im Overlay: Jetzt klappt die Erkennung, die KI fällt aus.</summary>
    [AvaloniaFact]
    public async Task Sending_again_from_the_overlay_says_so()
    {
        var (f, _, flow, ui) = Flow();
        using var _f = f;
        f.Pipeline.Failure = FakeFailure.SttNetwork;
        await flow.HandleAsync(HotkeyAction.Toggle);
        var send = flow.HandleAsync(HotkeyAction.OverlaySend);
        await Waits.For(() => flow.Overlay.CanRetry && flow.Overlay.State == OverlayState.Error);
        Set(f.Pipeline, RefineNotice.RawOnly);

        flow.Overlay.RetrySendCommand.Execute(null);
        await Waits.For(() => ui.Hints.Count > 0 && f.Controller.State == DictationState.Idle);

        Assert.Equal("Ohne KI eingefügt – Textverbesserung ausgefallen", ui.Hints[^1].Message);
        GC.KeepAlive(send); // endet mit dem Zeitfenster für „Erneut senden“
    }

    /// <summary>Während das erste Diktat noch verarbeitet wird, beginnt per Kürzel das zweite.</summary>
    [AvaloniaFact]
    public async Task A_dictation_overtaken_by_the_next_one_says_so_too()
    {
        var pipeline = new GatedRefinePipeline { RefineFailure = "Fake-401" };
        var (f, _, flow, ui) = Flow(pipeline);
        using var _f = f;
        await flow.HandleAsync(HotkeyAction.Toggle);
        f.Now += TimeSpan.FromSeconds(1);
        var first = flow.HandleAsync(HotkeyAction.Toggle);
        await Waits.For(() => pipeline.Refining(1));
        await flow.HandleAsync(HotkeyAction.Toggle);
        Assert.Equal(DictationState.Recording, f.Controller.State);

        pipeline.Release(1);
        await first.Within();

        Assert.Equal("Ohne KI eingefügt – Textverbesserung ausgefallen", ui.Hints[^1].Message);
        Assert.Equal(DictationState.Recording, f.Controller.State);
        await flow.HandleAsync(HotkeyAction.OverlayDiscard);
    }

    private static (ControllerFixture F, InsertRig Rig, InputFlow Flow, FakePresenter Ui) Flow(IDictationPipeline? pipeline = null)
    {
        var rig = new InsertRig();
        ControllerFixture? f = null;
        var sink = new InsertOutputSink(new CaptureSink(), rig.Inserter, () => InsertMode.Paste, () => f!.Controller.Settings.Output);
        f = new ControllerFixture(Polish(), sink, pipeline: pipeline);
        var ui = new FakePresenter();
        return (f, rig, new InputFlow(f.Controller, sink, ui, () => rig.Windows.Current, _ => { }), ui);
    }

    [AvaloniaTheory]
    [InlineData(OutputHint.Copied, "Ohne KI kopiert – Strg+V. Textverbesserung ausgefallen")]
    [InlineData(OutputHint.PasswordField, "Passwortfeld – nicht eingefügt")]
    public void A_password_field_comes_first(OutputHint hint, string expected)
    {
        using var f = new ControllerFixture(Polish());
        var ui = new FakePresenter();
        var sink = new InsertOutputSink(new CaptureSink(), new InsertRig().Inserter, () => InsertMode.Paste, () => new OutputSettings());

        new InputFlow(f.Controller, sink, ui, () => 0, _ => { }).ShowHint(hint, RefineNotice.RawOnly);

        Assert.Equal(expected, ui.Hints[^1].Message);
    }

    [AvaloniaFact]
    public async Task Stage_and_history_say_without_ai_until_it_works_again()
    {
        using var f = new ControllerFixture(Polish());
        using var stage = new StageViewModel(f.Controller, () => { }, () => { });
        Set(f.Pipeline, RefineNotice.RawOnly);

        f.Controller.Start();
        await f.Controller.StopAsync();

        Assert.Equal(("Glätten · ohne KI", false), (stage.ResultBadge, stage.ResultUsedAi));
        Assert.Equal("Glätten · ohne KI", await NewestLabelAsync(f));

        Set(f.Pipeline, RefineNotice.None);
        f.Now = f.Now.AddMinutes(1);
        f.Controller.Start();
        await f.Controller.StopAsync();

        Assert.Equal(("Glätten · KI", true), (stage.ResultBadge, stage.ResultUsedAi));
        Assert.Equal("Glätten", await NewestLabelAsync(f));
    }

    /// <summary>Das Etikett gehört zum Ergebnis, nicht zum Modus, der danach gewählt wurde.</summary>
    [AvaloniaFact]
    public async Task The_label_names_the_mode_the_result_was_made_with()
    {
        using var f = new ControllerFixture();
        using var stage = new StageViewModel(f.Controller, () => { }, () => { });
        f.Controller.SetStage("off");
        f.Controller.Start();
        await f.Controller.StopAsync();

        f.Controller.SetStage("polish");

        Assert.Equal("", stage.ResultBadge); // roher Text, keine KI
    }

    private static async Task<string> NewestLabelAsync(ControllerFixture f) =>
        HistoryRow.Build(await f.Controller.HistoryIfEnabledAsync(), DateTimeOffset.Now)[0].StageLabel;
}
