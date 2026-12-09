using WhisperLoom.App.Features.Profiles;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Platform.Windows.TextOutput;
using WhisperLoom.App.Services;
using WhisperLoom.Core.Contracts;

namespace WhisperLoom.App.Platform.Windows.Input;

/// <summary>
/// Extras des Tastenkürzel-Ablaufs (WLD-P5b): erneut einfügen, Tray-Verlauf und App-Profile des Zielfensters. Während einer Erfassung bzw. eines Einfügens (<see cref="_busy"/>) startet kein zweiter Ablauf.
/// </summary>
public sealed partial class InputFlow
{
    /// <summary>
    /// Fügt <paramref name="text"/> in <paramref name="target"/> ein (Ausgabemodus des Profils, ohne Enter); ist das Ziel weg,
    /// liegt der Text in der Zwischenablage (Toast). Hotkey „erneut einfügen“ und Klick im Tray-Verlauf.
    /// </summary>
    /// <returns>Ergebnis des Einfügens (<see cref="InsertOutcome"/>), "busy" oder "error".</returns>
    /// <param name="keepCopy">Text danach auch in der Zwischenablage lassen (Tray-Verlauf, W2-OUT).</param>
    public async Task<string> InsertTextAsync(IntPtr target, string text, bool keepCopy = false)
    {
        if (_busy || _controller.State != DictationState.Idle || _mode != Mode.None)
        {
            return "busy";
        }
        _busy = true;
        try
        {
            return await InsertCoreAsync(target, text, keepCopy);
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task<string> InsertCoreAsync(IntPtr target, string text, bool keepCopy = false)
    {
        _target = target;
        _sink.Arm(target, pressEnter: false, InsertModeOf(ProfileFor(target)), keepCopy);
        try
        {
            // X-5 (WD-FIXES): Text aus einem eigenen Modus geht in Konsolen einzeilig und ohne Enter hinaus (Vertrag V2).
            await _sink.WriteAsync(text, await _controller.IsCustomModeTextAsync(text), CancellationToken.None);
        }
        catch (IOException)
        {
            _sink.Disarm();
            Toast("Error_Output");
            return "error";
        }
        return _sink.LastOutcome?.ToString() ?? "done";
    }

    /// <summary>
    /// Klick im Tray-Verlauf: ins Ziel des letzten Diktats (Tray-Klick nimmt den Fokus) und immer auch in die Zwischenablage
    /// (W2-OUT: früher ging der Text verloren, wenn dort kein Eingabefeld den Fokus hatte – die alte Zwischenablage wurde
    /// wiederhergestellt). Kein Eingabefeld → nur Zwischenablage mit Hinweis.
    /// </summary>
    public Task<string> InsertRecentAsync(string text) => InsertTextAsync(_sink.LastTarget, text, keepCopy: true);

    /// <summary>Hotkey bzw. CLI „erneut einfügen“ ins Vordergrundfenster.</summary>
    /// <returns>Ergebnis des Einfügens, "no-entry" (Toast) oder "busy".</returns>
    public async Task<string> ReinsertAsync()
    {
        if (_busy || _controller.State != DictationState.Idle || _mode != Mode.None)
        {
            return "busy";
        }
        var target = _foreground();
        _busy = true;
        try
        {
            var text = await _controller.LatestTextAsync();
            if (string.IsNullOrEmpty(text))
            {
                _target = target;
                Toast("Reinsert_Nothing");
                return "no-entry";
            }
            return await InsertCoreAsync(target, text);
        }
        finally
        {
            _busy = false;
        }
    }

    private ProfileMatch? ProfileFor(IntPtr window) =>
        _describe is null || window == IntPtr.Zero
            ? null
            : AppProfiles.Resolve(SettingsStore.Desktop(_controller.Settings).Profiles, _describe(window));

    private static InsertMode? InsertModeOf(ProfileMatch? match) =>
        match is { Profile.InsertMode.Length: > 0 } ? InsertModes.FromKey(match.Profile.InsertMode) : null;

    /// <summary>Öffnet Einstellungen › Modi („Bearbeiten …“ im Wähler); null ohne App (Tests).</summary>
    public Action? OpenModes { get; set; }

    /// <summary>Modus-Wähler im Overlay (W2-OUT, WD-MODES-UI): „Aus“ (0) + 4 Plätze + „Eigene“ wie im Tray.</summary>
    private Design.StagePickerViewModel CreateStagePicker()
    {
        var picker = new Design.StagePickerViewModel(ModeSlots.Dictation(_controller.Settings.Refine), PickerActive(),
            ModeSlots.Customs(_controller.Settings.Refine), zeroForOff: true)
        {
            // X-2 (WD-FIXES): Profil mit eigener Stufe → eigene Modi wirkten nicht (EffectiveRefine), also Hinweis statt Wahl.
            CustomBlockedHint = _controller.ActiveProfile is { Profile.Stage.Length: > 0 } ? Loc.Instance["Fix_PickerCustomInProfile"] : null,
        };
        picker.Chosen += ChooseStage;
        picker.Cancelled += () => Overlay.IsStagePickerOpen = false;
        picker.EditRequested += () =>
        {
            Overlay.IsStagePickerOpen = false;
            OpenModes?.Invoke();
        };
        return picker;
    }

    /// <summary>Wirksamer Modus fürs Häkchen: mit Profil-Stufe die des Profils, sonst der aktive (eigener vor Stufe).</summary>
    private string PickerActive() =>
        _controller.ActiveProfile is { Profile.Stage.Length: > 0 } ? _controller.EffectiveStage.Key() : _controller.ActiveModeKey;

    /// <summary>
    /// Gewählter Modus gilt wie der Hotkey: eingebaute Stufe fürs Profil des Ziels, sonst als Standard; eigene Modi gelten
    /// allgemein (Profile kennen keine eigenen Modi). „Eigene“ lässt den Wähler offen: erneuter Tipp schaltet weiter.
    /// </summary>
    internal void ChooseStage(string key)
    {
        if (ModeSlots.IsCustom(key))
        {
            try
            {
                _controller.SelectMode(key);
            }
            catch (ArgumentException)
            {
                return;
            }
            Overlay.Stage = StageLabel();
            if (Overlay.StagePicker is { } own)
            {
                own.Update(ModeSlots.Dictation(_controller.Settings.Refine), PickerActive(), ModeSlots.Customs(_controller.Settings.Refine));
            }
            Overlay.IsStagePickerOpen = key == ModeSlots.OwnKey;
            return;
        }
        if (_controller.ActiveProfile is { } match)
        {
            _controller.SetProfileStage(match.Index, key);
        }
        else
        {
            try
            {
                _controller.SetStage(key);
            }
            catch (ArgumentException)
            {
                return;
            }
        }
        Overlay.Stage = StageLabel();
        if (Overlay.StagePicker is { } picker)
        {
            picker.Update(ModeSlots.Dictation(_controller.Settings.Refine), PickerActive(), ModeSlots.Customs(_controller.Settings.Refine));
        }
        Overlay.IsStagePickerOpen = false;
    }

    /// <summary>Stufen-Hotkey: mit aktivem Profil (laufendes Diktat bzw. Vordergrundfenster) dessen Stufe, sonst die Standard-Stufe.</summary>
    private void NextStage()
    {
        var match = _mode == Mode.None ? ProfileFor(_foreground()) : _controller.ActiveProfile;
        string label;
        if (match is not null)
        {
            var stage = _controller.NextProfileStage(match.Index);
            label = $"{AppProfiles.DisplayName(match.Profile)} · {Loc.Instance["Stage_" + stage.Key()]}";
        }
        else
        {
            try
            {
                _controller.NextMode();
            }
            catch (ArgumentException)
            {
                return;
            }
            label = StageLabel();
        }
        if (_mode != Mode.Rewrite)
        {
            Overlay.Stage = label;
        }
        _ui.ShowHint("stage", Loc.Instance["Stage_Label"], label, StageHintDuration, _foreground(), Pill.HintTone.Stage);
    }
}
