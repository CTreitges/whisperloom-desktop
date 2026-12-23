using Avalonia.Threading;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;
using WhisperLoom.App.ViewModels;
using WhisperLoom.Core.Contracts;

namespace WhisperLoom.App.Setup;

/// <summary>
/// Die IT ändert Einstellungen oder Sperren, während der Assistent offen ist: per Befehl (<c>provision</c>, <c>import</c>,
/// <c>join</c>; <see cref="SettingsViewModel.LiveReloaded"/>) oder über den Abgleich mit der Firma, den ein solcher Befehl
/// anstößt. Der Assistent baut Arbeitskopie und Schritte neu auf (Vorbild: <c>SettingsShellViewModel</c>); ungespeicherte
/// Eingaben gelten weiter, soweit sie jetzt nicht gesperrt sind.
/// </summary>
public sealed partial class SetupViewModel
{
    /// <summary>Vor dem Neuaufbau: Das Fenster übernimmt Text aus Feldern, die ihn erst beim Verlassen abgeben.</summary>
    public event Action? CommitInput;

    private void OnLiveReloaded() => Dispatcher.UIThread.Post(Reload);

    /// <summary>Abgleich bzw. Verlassen der Firma; ohne neue Richtlinie bleibt der Assistent, wie er ist.</summary>
    private void OnManagementChanged() => Dispatcher.UIThread.Post(() =>
    {
        if (!ReferenceEquals(Settings.Policy, Settings.LivePolicy))
        {
            Reload();
        }
    });

    private void Reload()
    {
        // Fenster inzwischen zu (der Aufruf wartete im Dispatcher): nicht wieder an Controller und Firma anhängen.
        if (_disposed)
        {
            return;
        }
        CommitInput?.Invoke();
        var old = Settings;
        var fresh = old.ReopenWithEdits(stagePreset: _stageDefaultOpen && old.Stage.Value == _stageDefaultSet);
        fresh.Local.TakeModelRows(old.Local); // ein laufender Download bleibt sichtbar und anhaltbar
        KeepServerInput(old, fresh);
        Use(fresh);
        // Vorwahl der Stufe nur, solange die IT keine gesetzt hat (R-19).
        _stageDefaultOpen &= DictationController.StageOf(fresh.Current.Refine) == RefineMode.Off;
        if (!_stageDefaultOpen)
        {
            StageDefaultNote = "";
        }
        if (Steps.Contains(Current))
        {
            ApplyStageDefault();
        }
        else
        {
            Go(Steps.ToList().FindIndex(s => s > Current)); // Schritt jetzt Fest: weiter zum nächsten offenen („Fertig“ bleibt immer)
        }
        RaiseSettings();
        // Das reload der App hat die gespeicherte Sprache gesetzt; hier gilt weiter die im Assistenten gewählte.
        _uiLanguageBefore = SettingsStore.Desktop(fresh.Current).UiLanguage;
        Loc.Instance.SetLanguage(fresh.UiLanguage.Value);
    }

    /// <summary>Neue Arbeitskopie anhängen und die Schritte nach ihrer Richtlinie neu bilden.</summary>
    private void Use(SettingsViewModel fresh)
    {
        Detach(Settings);
        Settings = fresh;
        Managed = ManagedFor(fresh);
        Hotkey = new HotkeyCheck(fresh.Hotkeys, _recordHotkey);
        Attach(fresh);
        _ = fresh.LoadKeysAsync();
        Steps = BuildSteps();
    }

    /// <summary>Alles, was aus der Arbeitskopie abgeleitet ist.</summary>
    private void RaiseSettings()
    {
        OnPropertyChanged(nameof(DoneHint));
        OnPropertyChanged(nameof(DoneKeys));
        OnPropertyChanged(nameof(SkippedStepsText));
        OnPropertyChanged(nameof(ShowOnline));
        OnPropertyChanged(nameof(ShowOffline));
        OnPropertyChanged(nameof(SelectedModel));
        OnPropertyChanged(nameof(RecognitionFooter));
        OnPropertyChanged(nameof(ServerUrl));
        OnPropertyChanged(nameof(ServerModel));
        RaiseServer();
    }
}
