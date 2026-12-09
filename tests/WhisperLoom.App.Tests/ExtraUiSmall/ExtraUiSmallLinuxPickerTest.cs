using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using WhisperLoom.App.Design;
using WhisperLoom.App.Features.Selection;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Platform.Linux;
using WhisperLoom.App.Secrets;
using WhisperLoom.App.Tests.Features;
using WhisperLoom.App.Tests.Help;
using WhisperLoom.App.Services;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.Tests.Updates;
using WhisperLoom.App.ViewModels.Updates;
using WhisperLoom.App.Views.Help;
using WhisperLoom.App.Views.Updates;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Tests.ExtraUiSmall;

/// <summary>EXTRA-UI-SMALL U2: Der Linux-Markierungs-Wähler hat dieselben Einträge und Ziffern wie unter Windows; „Nach Anweisung“ (4) nimmt die Anweisung auf, der nächste <c>toggle</c> schreibt die Markierung um (echtes Wähler-Fenster).</summary>
public sealed class ExtraUiSmallLinuxPickerTest
{
    private sealed class Runner(string selection) : IProcessRunner
    {
        public Task<ProcessResult> RunAsync(string file, IReadOnlyList<string> args, string? stdin, CancellationToken ct) =>
            Task.FromResult(new ProcessResult(0, selection, ""));

        public Task<int> RunUntilExitAsync(string file, IReadOnlyList<string> args, string stdin, TimeSpan timeout, CancellationToken ct) =>
            throw new NotSupportedException();
    }

    /// <summary>Linux-Ablauf mit dem echten Wähler-Fenster; <paramref name="press"/> drückt im Fenster (null = Abbrechen per Esc).</summary>
    internal static (ControllerFixture F, List<string> Notes, LinuxSelectionFlow Flow, List<StageOption> Shown) LinuxFlow(
        WhisperLoomSettings settings, Key press, PhysicalKey physical, string text, string? snap = "EXTRA-UI-SMALL-U2.png")
    {
        var f = new ControllerFixture(settings);
        f.Controller.Rewriter = new FakeRewriter();
        f.Pipeline.RawText = "mach daraus eine Liste";
        var notes = new List<string>();
        var shown = new List<StageOption>();
        var flow = new LinuxSelectionFlow(f.Controller, new PrimarySelection(new Runner("markierter Text"), _ => null), picker =>
        {
            var done = new TaskCompletionSource<string?>();
            picker.Chosen += key => done.TrySetResult(key);
            picker.Cancelled += () => done.TrySetResult(null);
            var window = new SelectionPickerWindow(noActivate: false) { DataContext = picker, Width = 320, Height = 420 };
            window.Show();
            ModesUiKit.Settle(window);
            shown.AddRange(window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("stageOption"))
                .Select(b => (StageOption)b.DataContext!));
            if (snap is not null)
            {
                HelpButtonTest.Snap(window, snap);
            }
            window.View.Focus();
            window.KeyPress(press, RawInputModifiers.None, physical, text);
            window.Close();
            return done.Task;
        }, notes.Add);
        return (f, notes, flow, shown);
    }

    [AvaloniaFact]
    public async Task U2_linux_picker_offers_instruct_on_digit_4_and_rewrites_after_toggle()
    {
        Loc.Instance.SetLanguage("de");
        var settings = new WhisperLoomSettings { Refine = new RefineSettings { PromptEnabled = true } };
        var (f, notes, flow, shown) = LinuxFlow(settings, Key.D4, PhysicalKey.Digit4, "4");
        using (f)
        {
            Assert.Equal("instruction", await flow.RunAsync(null));
            // Wie der Windows-Wähler (gleiche Quelle SelectionPickerModes): Plätze in Reihenfolge, Ziffern 1–4.
            Assert.Equal(f.Controller.SelectionPickerModes().Select(e => e.Key), shown.Select(o => o.Key));
            Assert.Equal(["polish:1", "beautify:2", "prompt:3", "instruct:4"], shown.Select(o => $"{o.Key}:{o.NumberText}"));
            Assert.True(f.Controller.IsRecording);
            Assert.Equal(Loc.Instance["Extra_Selection_SpeakInstruction"], notes[^1]);

            Assert.Equal("done", await flow.FinishInstructionAsync());
            Assert.Equal(["[rewrite] mach daraus eine Liste"], f.Sink.Written);
            Assert.Null(await flow.FinishInstructionAsync()); // nichts mehr offen: toggle schaltet wieder normal
        }
    }

    [AvaloniaFact]
    public async Task U2_locked_instruct_is_shown_but_not_chosen()
    {
        Loc.Instance.SetLanguage("de");
        var settings = new WhisperLoomSettings { Refine = new RefineSettings { PromptEnabled = false } };
        var (f, _, flow, shown) = LinuxFlow(settings, Key.D4, PhysicalKey.Digit4, "4");
        using (f)
        {
            var run = flow.RunAsync(null);
            Assert.Contains(shown, o => o is { Key: "instruct", NumberText: "4", Locked: true });
            Assert.False(run.IsCompleted); // Hinweis statt Wahl: der Wähler bleibt offen
            Assert.False(f.Controller.IsRecording);
            Assert.Empty(f.Sink.Written);
        }
    }

    [AvaloniaFact]
    public async Task U2_cli_stage_instruct_respects_the_unlock()
    {
        Loc.Instance.SetLanguage("de");
        var settings = new WhisperLoomSettings { Refine = new RefineSettings { PromptEnabled = false } };
        var (f, notes, flow, _) = LinuxFlow(settings, Key.Escape, PhysicalKey.Escape, "");
        using (f)
        {
            // Wie Windows (EXTRA-CLI-IMPORT): ohne Freischaltung „mode-locked“ mit dem Sperr-Hinweis.
            Assert.Equal("mode-locked", await flow.RunAsync("instruct"));
            Assert.False(f.Controller.IsRecording);
            Assert.Equal(Loc.Instance["Nav_ModesLockedHint"], notes[^1]);
        }
    }
}
