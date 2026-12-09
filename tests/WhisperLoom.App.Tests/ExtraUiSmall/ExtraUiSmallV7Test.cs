using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Design;
using WhisperLoom.App.Features.Profiles;
using WhisperLoom.App.Features.Selection;
using WhisperLoom.App.Instance;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Platform.Windows.Input;
using WhisperLoom.App.Platform.Windows.TextOutput;
using WhisperLoom.App.Secrets;
using WhisperLoom.App.Services;
using WhisperLoom.App.Tests.Features;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.Tests.Windows;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;
using WhisperLoom.Core.Testing;

namespace WhisperLoom.App.Tests.ExtraUiSmall;

/// <summary>
/// EXTRA-UI-SMALL Nacharbeit Runde 1 (Vertrag Nachtrag V7): „Nach Anweisung“ auf einer Markierung — Platz <c>instruct</c> bzw.
/// Eintrag <c>instruction</c> unter IT-Sperre — gibt es unter Linux und Windows nur mit Freischaltung: ohne sie kein Eintrag im
/// Wähler und keine Ausführung (Ziffer, CLI), auch unter IT-Sperre; mit ihr wie „Prompt“ erlaubt. Prüfstelle ist die eine
/// Liste <see cref="ModeSlots.IsLocked"/>. Matrix je Plattform: {freigeschaltet, nicht} × {ohne, mit IT-Sperre}.
/// </summary>
public sealed class ExtraUiSmallV7Test : IDisposable
{
    private static readonly PolicySettings ItLock = new() { Locked = ["refine.stage"] };

    private readonly string _data = Path.Combine(Path.GetTempPath(), "wl-ui-small-v7-" + Guid.NewGuid().ToString("N"));
    private readonly InsertRig _rig = new();
    private readonly FakePresenter _ui = new();
    private readonly FakeRewriter _rewriter = new();
    private readonly FakeDictationPipeline _pipeline = new() { RawText = "Mach es kürzer" };
    private readonly FakeRecorder _recorder = new();

    public void Dispose()
    {
        if (Directory.Exists(_data))
        {
            Directory.Delete(_data, recursive: true);
        }
    }

    /// <summary>IT sperrt die Stufe auf „beautify“; ohne IT-Sperre Stufe „off“.</summary>
    private static WhisperLoomSettings Settings(bool unlocked, bool itLock) =>
        new() { Refine = new RefineSettings { Stage = itLock ? "beautify" : "off", PromptEnabled = unlocked } };

    /// <summary>Ziffer des Eintrags: unter IT-Sperre „Nach Anweisung umschreiben …“ hinter der Stufe (2), sonst Platz 4.</summary>
    private static (Key Key, PhysicalKey Physical, string Text) Digit(bool itLock) =>
        itLock ? (Key.D2, PhysicalKey.Digit2, "2") : (Key.D4, PhysicalKey.Digit4, "4");

    /// <summary>Was der Wähler zeigen muss: unter IT-Sperre die Stufe und nur freigeschaltet „instruction“; sonst „instruct“ gesperrt bzw. frei.</summary>
    private static void AssertEntries(IReadOnlyList<StageOption> shown, bool unlocked, bool itLock)
    {
        if (itLock)
        {
            Assert.Equal(unlocked ? ["beautify", ModeSlots.RewriteKey] : ["beautify"], shown.Select(o => o.Key));
            return;
        }
        Assert.Contains(shown, o => o.Key == "instruct" && o.Locked == !unlocked);
        Assert.DoesNotContain(shown, o => o.Key == ModeSlots.RewriteKey);
    }

    // --- Linux ---------------------------------------------------------------------------------------------------------

    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Linux_picker_entry_and_digit_follow_the_unlock(bool unlocked, bool itLock)
    {
        Loc.Instance.SetLanguage("de");
        var (key, physical, text) = Digit(itLock);
        var (f, _, flow, shown) = ExtraUiSmallLinuxPickerTest.LinuxFlow(Settings(unlocked, itLock), key, physical, text, snap: null);
        using (f)
        {
            if (itLock)
            {
                f.Controller.Policy = ItLock;
            }
            var run = flow.RunAsync(null);

            AssertEntries(shown, unlocked, itLock);
            if (unlocked)
            {
                Assert.Equal("instruction", await run);
                Assert.True(f.Controller.IsRecording);
            }
            else
            {
                Assert.False(run.IsCompleted && run.Result == "instruction");
                Assert.False(f.Controller.IsRecording);
                Assert.Empty(f.Sink.Written);
            }
        }
    }

    [AvaloniaTheory]
    [InlineData("instruct", false, false)]
    [InlineData("instruction", false, false)]
    [InlineData("instruct", false, true)]
    [InlineData("instruction", false, true)]
    [InlineData("INSTRUCTION", false, true)]
    [InlineData("instruct", true, false)]
    [InlineData("instruction", true, false)]
    [InlineData("instruct", true, true)]
    [InlineData("instruction", true, true)]
    public async Task Linux_cli_rewrites_by_instruction_only_with_unlock(string stage, bool unlocked, bool itLock)
    {
        Loc.Instance.SetLanguage("de");
        var (f, notes, flow, _) = ExtraUiSmallLinuxPickerTest.LinuxFlow(Settings(unlocked, itLock), Key.Escape, PhysicalKey.Escape, "", snap: null);
        using (f)
        {
            if (itLock)
            {
                f.Controller.Policy = ItLock;
            }

            var result = await flow.RunAsync(stage);

            Assert.Equal(unlocked ? "instruction" : "mode-locked", result);
            Assert.Equal(unlocked, f.Controller.IsRecording);
            if (!unlocked)
            {
                Assert.Equal(Loc.Instance["Nav_ModesLockedHint"], notes[^1]);
                Assert.Null(await flow.FinishInstructionAsync()); // nichts offen: der nächste toggle schreibt nichts um
                Assert.Empty(f.Sink.Written);
            }
        }
    }

    // --- Windows -------------------------------------------------------------------------------------------------------

    /// <summary>Wie <c>App.StartWindowsInput</c> (Muster aus <see cref="ExtraCliImportUnlockPathsTest"/>).</summary>
    private (AppHost Host, InputFlow Flow) Windows(bool unlocked, bool itLock)
    {
        new SettingsStore(_data).Save(Settings(unlocked, itLock));
        var sink = new InsertOutputSink(new CaptureSink(), _rig.Inserter, () => InsertMode.Paste);
        var host = new AppHost(new AppOptions(_data), new MemorySecretStore(), _ => _pipeline, _recorder, sink);
        host.Controller.Rewriter = _rewriter;
        if (itLock)
        {
            host.Controller.Policy = ItLock;
        }
        _rig.Windows.Alive.Add(7);
        var flow = new InputFlow(host.Controller, new InsertOutputSink(new CaptureSink(), _rig.Inserter, () => InsertMode.Paste), _ui,
            () => _rig.Windows.Current, _ => { }, _ => new WindowInfo("notepad", "Unbenannt - Editor")) { Selection = SelectionTesting.Wiring(_rig) };
        host.ProcessSelection = (stage, tray) => tray ? flow.ProcessSelectionFromTrayAsync() : flow.ProcessSelectionFromCliAsync(stage);
        _rig.Keys.Selection = "Ein markierter Satz.";
        return (host, flow);
    }

    /// <summary>Wähler im echten Fenster zeigen, Einträge lesen und die Taste drücken (wie Linux).</summary>
    private static List<StageOption> PressInWindow(StagePickerViewModel picker, Key key, PhysicalKey physical, string text)
    {
        var window = new SelectionPickerWindow(noActivate: false) { DataContext = picker, Width = 320, Height = 420 };
        window.Show();
        ModesUiKit.Settle(window);
        var shown = window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("stageOption"))
            .Select(b => (StageOption)b.DataContext!).ToList();
        window.View.Focus();
        window.KeyPress(key, RawInputModifiers.None, physical, text);
        window.Close();
        return shown;
    }

    [AvaloniaTheory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Windows_picker_entry_and_digit_follow_the_unlock(bool unlocked, bool itLock)
    {
        Loc.Instance.SetLanguage("de");
        var (_, flow) = Windows(unlocked, itLock);
        await flow.HandleAsync(HotkeyAction.Selection);
        var (key, physical, text) = Digit(itLock);

        var shown = PressInWindow(flow.Picker!, key, physical, text);

        AssertEntries(shown, unlocked, itLock);
        Assert.Equal(unlocked, _recorder.Running);
        if (unlocked)
        {
            await flow.HandleAsync(HotkeyAction.Selection); // zweiter Druck beendet die Anweisung
            Assert.Equal(("Ein markierter Satz.", "Mach es kürzer"), (_rewriter.Calls.Single().Selection, _rewriter.Calls.Single().Instruction));
        }
        else
        {
            Assert.Empty(_rewriter.Calls);
        }
    }

    [AvaloniaTheory]
    [InlineData("instruct", false, false)]
    [InlineData("instruction", false, false)]
    [InlineData("instruct", false, true)]
    [InlineData("instruction", false, true)]
    [InlineData("instruct", true, false)]
    [InlineData("instruction", true, false)]
    [InlineData("instruct", true, true)]
    [InlineData("instruction", true, true)]
    public async Task Windows_cli_rewrites_by_instruction_only_with_unlock(string stage, bool unlocked, bool itLock)
    {
        var (host, flow) = Windows(unlocked, itLock);

        var response = await host.ExecuteAsync("process-selection", CommandLine.Parse(["process-selection", "--stage", stage]).Args);

        Assert.Equal(unlocked ? ("instruction", true) : ("mode-locked", false), (response.Message, response.Ok));
        Assert.Equal(unlocked, _recorder.Running);
        await flow.HandleAsync(HotkeyAction.Selection);
        Assert.Equal(unlocked ? 1 : 0, _rewriter.Calls.Count);
    }
}
