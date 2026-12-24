using WhisperLoom.App.Features.Profiles;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Platform.Windows.Overlay;
using WhisperLoom.App.Platform.Windows.TextOutput;
using WhisperLoom.App.Services;
using WhisperLoom.Core.Contracts;

namespace WhisperLoom.App.Platform.Windows.Input;

/// <summary>
/// Komfort der Tastenkürzel (W2-OUT, Prüfrunde 1): Längen-Takt (Hinweis ab 10 min, bei 12 min hält die Aufnahme an bzw. beim
/// Halten wird gesendet) und „Erneut senden“ im Overlay. Kürzel während der Verarbeitung = nächste Aufnahme, Doppeldruck bzw.
/// Escape = ohne KI (W3-NEXT, <see cref="DictationController.TryDoublePress"/>).
/// </summary>
public sealed partial class InputFlow
{
    /// <summary>So lange bleibt das Overlay nach einem wiederholbaren Fehler offen (Knopf „Erneut senden“).</summary>
    public static readonly TimeSpan RetryWindow = TimeSpan.FromSeconds(12);

    /// <summary>Zählt jedes per Kürzel begonnene Diktat (<see cref="Begin"/>, W3-NEXT): wem gehören Overlay und Pille?</summary>
    private int _run;

    /// <summary>
    /// Kürzel (Umschalten oder Halten) während „Wird verarbeitet …“ (W3-NEXT): sofort die nächste Aufnahme; das laufende Diktat
    /// fügt sein Ergebnis danach ins eigene Ziel ein. Ein Doppeldruck startet nichts (<see cref="Begin"/> → "skipped").
    /// </summary>
    private bool StartNext(HotkeyAction action)
    {
        if (action is not (HotkeyAction.Toggle or HotkeyAction.HoldStart) || _mode != Mode.None || !_controller.CanStartNext)
        {
            return false;
        }
        // Overlay bzw. Pille des laufenden Diktats gehören ab jetzt der neuen Aufnahme.
        _ui.HideOverlay();
        _ui.HidePill();
        var hold = action == HotkeyAction.HoldStart;
        if (Begin(hold ? Mode.Hold : Mode.Toggle, _foreground()))
        {
            if (hold)
            {
                _ui.ShowPill(_target);
            }
            else
            {
                OpenOverlay(StageLabel());
            }
        }
        return true;
    }

    /// <summary>
    /// Aufnahme von außen (Tray, CLI/IPC <c>toggle</c>), während ein Kürzel-Diktat „Wird verarbeitet …“ zeigt (Kandidat 39,
    /// TS-WTRAY): Overlay bzw. Pille im Zustand Verarbeitung gehören nicht zu dieser Aufnahme und schließen. Das laufende Diktat
    /// fügt sein Ergebnis weiter in sein eigenes Ziel ein; die neue Aufnahme geht wie jede Tray-Aufnahme in die Zwischenablage.
    /// Das geschlossene Overlay gehört dann keinem Diktat mehr (<see cref="_run"/>): ein Fehler des laufenden Diktats bzw. von
    /// „Erneut senden“ kommt wie bei <see cref="Superseded"/> als Fehler-Hinweis, nicht im versteckten Overlay (Prüfer-Befund,
    /// PR #60). Bei eigenen Starts (<see cref="Begin"/> setzt den Modus erst danach) ist das Overlay schon zu bzw. öffnet
    /// gleich neu, und <see cref="Begin"/> zählt den Lauf ohnehin weiter: dort ändert sich nichts.
    /// </summary>
    private void CloseProcessingForOutsideStart(System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(DictationController.State) || _mode != Mode.None || _controller.State != DictationState.Recording)
        {
            return;
        }
        if (Overlay.State == OverlayState.Processing)
        {
            _run++;
            _ui.HideOverlay();
        }
        // Ohne eigenen Modus zeigt die Pille höchstens noch die Verarbeitung eines gehaltenen Diktats.
        _ui.HidePill();
    }

    /// <summary>
    /// Hat nach <paramref name="run"/> schon das nächste Diktat per Kürzel begonnen (W3-NEXT; auch wenn es inzwischen selbst
    /// verarbeitet wird), gehören Overlay, Pille und gemerktes Ziel ihm: Vom fertigen Diktat bleibt nur ein Hinweis (Fehler, ohne KI).
    /// </summary>
    private bool Superseded(int run, StopOutcome outcome)
    {
        if (run == _run)
        {
            return false;
        }
        AfterResult(outcome);
        return true;
    }

    /// <summary>Hinweis nach dem Halten: Fehler bzw. „ohne KI eingefügt“, „nichts zu ändern“ – aus dem Ergebnis genau dieses Diktats.</summary>
    private void AfterResult(StopOutcome outcome)
    {
        if (outcome.Code == "error")
        {
            ErrorToast(outcome.ErrorKey ?? "Overlay_Error");
        }
        else if (outcome.Code == "done")
        {
            HintAfterRefine(outcome.Refined);
        }
    }

    /// <summary>
    /// KI gescheitert, Rohtext eingefügt (Android: Rohtext mit Hinweis, W2-OUT), oder die KI hat nichts geändert: Hinweis. Steht
    /// schon „Kopiert“ da, ersetzt ihn einer, der beides sagt.
    /// </summary>
    private void HintAfterRefine(Core.Contracts.RefinedText? refined)
    {
        if (refined is { Notice: not Core.Contracts.RefineNotice.None and var notice }
            && _delivered.TryGetValue(refined, out var hint) && hint is not Core.Output.OutputHint.PasswordField)
        {
            Toast(Output.OutputHints.Key((Core.Output.OutputHint)hint, notice));
        }
    }

    /// <summary>
    /// Wie die Ausgabe je Ergebnis ausging (<see cref="Core.Output.OutputHint"/>). <c>LastOutcome</c> der Senke kann schon zum nächsten
    /// Diktat gehören; ein Eintrag verschwindet mit seinem Ergebnis.
    /// </summary>
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Core.Contracts.RefinedText, object> _delivered = [];

    /// <summary>Längen-Takt aus <see cref="Tick"/>.</summary>
    private void LengthTick()
    {
        if (_mode == Mode.None)
        {
            return;
        }
        switch (_controller.CheckLength())
        {
            case "long":
                Toast("Recording_Long");
                break;
            case "capped" when _mode == Mode.Hold:
                // Beim Halten gibt es kein Weiter: wie Loslassen senden (die spätere echte Freigabe läuft ins Leere).
                Toast("Recording_Capped");
                _ = HandleAsync(HotkeyAction.HoldEnd);
                break;
            case "capped":
                Overlay.State = OverlayState.Paused;
                Toast("Recording_Capped");
                break;
        }
    }

    /// <summary>
    /// Knopf „Verwerfen“ nach einem Fehler (k3.html Befund 6): Overlay zu und das gemerkte Audio weg – auch „Erneut senden“ im
    /// Tray verschwindet. Nur, solange das Overlay den Fehler zeigt und kein neues Diktat läuft.
    /// </summary>
    private void DismissError()
    {
        if (_mode != Mode.None || Overlay.State != OverlayState.Error)
        {
            return;
        }
        _controller.DropRetry();
        Overlay.CanRetry = false;
        _ui.HideOverlay();
    }

    /// <summary>Knopf „Erneut senden“ im Overlay: gemerktes Audio ins selbe Ziel.</summary>
    private async Task RetryFromOverlayAsync()
    {
        if (!_controller.CanRetry || _mode != Mode.None)
        {
            return;
        }
        Overlay.CanRetry = false;
        Overlay.ErrorKey = null;
        Overlay.State = OverlayState.Processing;
        _sink.Arm(_target, null, null, trailingSpace: _controller.Settings.Polish.TrailingSpace, leadingSpace: true);
        var run = _run;
        var outcome = await _controller.RetryDictationAsync();
        if (Superseded(run, outcome))
        {
            return;
        }
        _sink.Disarm();
        if (outcome.Code == "error")
        {
            Overlay.ErrorKey = outcome.ErrorKey;
            Overlay.CanRetry = _controller.CanRetry;
            Overlay.State = OverlayState.Error;
            return;
        }
        _ui.HideOverlay();
        AfterResult(outcome);
    }

    /// <summary>Hinweis aus dem Längen-Takt der App (Diktate ohne Kürzel).</summary>
    public void ShowNotice(string key) => Toast(key);

    /// <summary>Hinweis nach der Ausgabe: „Kopiert – Strg+V“ bzw. „Passwortfeld – nicht eingefügt“.</summary>
    /// <param name="notice">Was die KI getan hat: So stimmt der Hinweis auch, wenn er erst nach dem aus <see cref="HintAfterRefine"/> erscheint.</param>
    public void ShowFallback(InsertOutcome outcome, Core.Contracts.RefineNotice notice = Core.Contracts.RefineNotice.None) =>
        ShowHint(outcome.Hint(), notice);

    /// <summary>Hinweis anzeigen (auch für Tray-Kopieren und Ausgaben ohne Einfügen).</summary>
    /// <param name="notice">Dazu, wenn die KI ausgefallen ist oder nichts geändert hat.</param>
    public void ShowHint(Core.Output.OutputHint hint, Core.Contracts.RefineNotice notice = Core.Contracts.RefineNotice.None)
    {
        switch (hint)
        {
            case Core.Output.OutputHint.Copied when notice != Core.Contracts.RefineNotice.None:
                Toast(Output.OutputHints.Key(hint, notice));
                break;
            case Core.Output.OutputHint.Copied:
                // „Kopiert – einfügen mit Strg+V“ mit Tastenkappe (overlay.html Befund 9).
                _ui.ShowHint("toast", "WhisperLoom", Loc.Instance["Hint_Copied"], ToastDuration, _target, Pill.HintTone.Copied, [Loc.Instance["Keycap_Paste"]]);
                break;
            case Core.Output.OutputHint.None:
                break;
            default:
                _ui.ShowHint("toast", "WhisperLoom", Loc.Instance[Output.OutputHints.Key(hint)], ToastDuration, _target, Pill.HintTone.Warning);
                break;
        }
    }

    /// <summary>Fehler-Toast; ist „Erneut senden“ möglich, mit Hinweis aufs Tray-Menü.</summary>
    private void ErrorToast(string key)
    {
        var text = Loc.Instance[key];
        _ui.ShowHint("toast", "WhisperLoom", _controller.CanRetry ? Loc.Instance.Format("Error_WithRetry", text) : text, ErrorDuration, _target,
            Pill.HintTone.Error);
    }

    /// <summary>Kurzer Hinweis; Grenzen und verlorene bzw. gesperrte Ergebnisse als Warnung, Fehler als Fehler, der Rest als Auskunft.</summary>
    private void Toast(string key) =>
        _ui.ShowHint("toast", "WhisperLoom", Loc.Instance[key], ToastDuration, _target, ToneOf(key));

    internal static Pill.HintTone ToneOf(string key) => key switch
    {
        "Recording_Capped" or "Output_Hint_Password" or "Rewrite_TargetChanged" or "Rewrite_Locked" or "Selection_StageUnavailable"
            or "Output_Hint_RawNoKey" or "Output_Hint_CopiedRawNoKey" or "Nav_ModesLockedHint" or HttpClients.InvalidAddressKey or HttpClients.InvalidManagedKey
                or SettingsRecovery.NoticeKey or SettingsRecovery.ResetKey or SettingsRecovery.NoCopyKey
                or SettingsRecovery.ResetNoCopyKey => Pill.HintTone.Warning,
        _ when key.StartsWith("Error_", StringComparison.Ordinal) || key == "Overlay_Error" => Pill.HintTone.Error,
        _ => Pill.HintTone.Info,
    };

    /// <summary>
    /// Modus des laufenden Diktats; mit Profil als „Profil · Stufe“. Ohne eigene Profil-Stufe gilt der aktive eigene Modus
    /// (WD-MODES-UI: Chip nennt ihn, auch ohne Platz).
    /// </summary>
    private string StageLabel()
    {
        var m = _controller.ActiveProfile;
        var stage = m is { Profile.Stage.Length: > 0 } || _controller.StageLocked
            ? Loc.Instance["Stage_" + _controller.EffectiveStage.Key()]
            : _controller.ActiveModeLabel;
        return m is not null ? $"{AppProfiles.DisplayName(m.Profile)} · {stage}" : stage;
    }
}
