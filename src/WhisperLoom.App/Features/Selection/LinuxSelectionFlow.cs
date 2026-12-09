using WhisperLoom.App.Design;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Platform.Linux;
using WhisperLoom.App.Services;
using WhisperLoom.Core.Contracts;

namespace WhisperLoom.App.Features.Selection;

/// <summary>
/// „Markierung verarbeiten“ unter Linux (W2-SEL, Entscheidung Orchestrator): <c>WhisperLoom process-selection [--stage &lt;id&gt;]</c>
/// über ein Kürzel der Desktop-Umgebung. Liest die Primärauswahl, zeigt den Stufen-Wähler als eigenes Fenster (ohne
/// <c>--stage</c>) und legt das Ergebnis in die Zwischenablage (Hinweis „Kopiert – Strg+V“ kommt von der Ausgabe).
/// „Nach Anweisung“ (EXTRA-UI-SMALL, U2) wie unter Windows: dieselben Einträge und Ziffern im Wähler; die Wahl startet die
/// Aufnahme der Anweisung, der nächste <c>toggle</c> (<see cref="FinishInstructionAsync"/>) schreibt die Markierung danach um.
/// </summary>
internal sealed class LinuxSelectionFlow(
    DictationController controller,
    PrimarySelection primary,
    Func<StagePickerViewModel, Task<string?>> pick,
    Action<string> notify)
{
    /// <summary>Markierung, deren Anweisung gerade aufgenommen wird; null = kein Umschreiben offen (verfällt mit dem Ende dieser Aufnahme).</summary>
    private string? _rewrite;

    /// <returns>"done", "error", "empty", "no-tool", "cancelled", "busy", "stage-locked", "stage-unavailable", "mode-locked" oder "instruction"
    /// (Aufnahme der Anweisung läuft) bzw. ein Fehler-Code von <see cref="DictationController.Start"/>.</returns>
    public async Task<string> RunAsync(string? stage)
    {
        if (controller.State != DictationState.Idle)
        {
            return "busy";
        }
        var stages = controller.SelectionStages();
        if (stages.Count == 0)
        {
            notify(Loc.Instance["Rewrite_Locked"]);
            return "stage-locked";
        }
        var read = await primary.ReadAsync(CancellationToken.None);
        if (read.MissingTool is { } tool)
        {
            notify(Loc.Instance.Format("Selection_NoTool", tool));
            return "no-tool";
        }
        if (string.IsNullOrWhiteSpace(read.Text))
        {
            notify(Loc.Instance["Selection_Empty"]);
            return "empty";
        }
        if (stage is null)
        {
            // WD-MODES-UI: Plätze + „Eigene“ wie beim Diktat; dieselben Einträge wie der Windows-Wähler (U2).
            var picker = new StagePickerViewModel(controller.SelectionPickerModes(), controller.ActiveModeKey,
                ModeSlots.Customs(controller.Settings.Refine));
            stage = await pick(picker);
            if (stage is null)
            {
                return "cancelled";
            }
        }
        if (DictationController.IsInstruction(stage))
        {
            return StartInstruction(read.Text, stage);
        }
        string result;
        try
        {
            result = await controller.ProcessSelectionAsync(read.Text, stage);
        }
        catch (ArgumentException)
        {
            notify(Loc.Instance["Selection_StageUnavailable"]);
            return "stage-unavailable";
        }
        if (result == "error")
        {
            notify(Loc.Instance[controller.LastErrorKey ?? "Selection_Failed"]);
        }
        return result;
    }

    /// <summary>
    /// Nächster <c>toggle</c> bei laufender Anweisung: Aufnahme beenden und die Markierung danach umschreiben (Ergebnis in die
    /// Zwischenablage). null = kein Umschreiben offen (Aufnahme inzwischen verworfen oder beendet), der Aufrufer schaltet normal um.
    /// </summary>
    public async Task<string?> FinishInstructionAsync()
    {
        if (_rewrite is not { } selection)
        {
            return null;
        }
        _rewrite = null;
        if (!controller.IsRecording)
        {
            return null;
        }
        var result = await controller.StopAndRewriteAsync(selection);
        if (result == "error")
        {
            notify(Loc.Instance[controller.LastErrorKey ?? "Rewrite_Failed"]);
        }
        return result;
    }

    /// <summary>
    /// Umschreiben nach Anweisung nur freigeschaltet, auch unter IT-Sperre (Vertrag Nachtrag V7), über die eine Liste
    /// <see cref="ModeSlots.IsLocked"/> wie unter Windows (<c>InputFlow.ChooseSelectionAsync</c>).
    /// </summary>
    private string StartInstruction(string selection, string key)
    {
        if (ModeSlots.IsLocked(controller.Settings.Refine, key))
        {
            notify(Loc.Instance["Nav_ModesLockedHint"]);
            return "mode-locked";
        }
        var started = controller.Start();
        if (started != "recording")
        {
            notify(Loc.Instance[controller.LastErrorKey ?? "Selection_Failed"]);
            return started;
        }
        _rewrite = selection;
        controller.PropertyChanged += DropWhenRecordingEnds;
        notify(Loc.Instance["Extra_Selection_SpeakInstruction"]);
        return "instruction";
    }

    /// <summary>
    /// FOLGE-LINUX-REWRITE: Endet die Aufnahme der Anweisung auf einem anderen Weg als dem nächsten <c>toggle</c> (Verb
    /// <c>cancel</c> oder <c>stop</c>, Tray, Bühne, Fehlgriff zu kurz), verfällt die Markierung. Sonst schriebe der nächste
    /// <c>toggle</c> nach einem Start per Verb <c>start</c> oder Tray das neue Diktat als Anweisung auf die alte Markierung um.
    /// Pause/Weiter (auch die Längen-Grenze) lassen die Aufnahme bestehen und die Markierung offen.
    /// </summary>
    private void DropWhenRecordingEnds(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(DictationController.State) || controller.IsRecording)
        {
            return;
        }
        controller.PropertyChanged -= DropWhenRecordingEnds;
        _rewrite = null;
    }

    /// <summary>Wähler als eigenes kleines Fenster (Linux): Klick, ↑/↓, Tab, 1–9, Enter wählen, Esc bzw. Schließen bricht ab.</summary>
    public static Task<string?> PickInWindowAsync(StagePickerViewModel picker)
    {
        var done = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var window = new SelectionPickerWindow(noActivate: false) { DataContext = picker, WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterScreen };
        picker.Chosen += key =>
        {
            done.TrySetResult(key);
            window.Close();
        };
        picker.Cancelled += () =>
        {
            done.TrySetResult(null);
            window.Close();
        };
        window.Closed += (_, _) => done.TrySetResult(null);
        window.Show();
        window.Activate();
        return done.Task;
    }
}
