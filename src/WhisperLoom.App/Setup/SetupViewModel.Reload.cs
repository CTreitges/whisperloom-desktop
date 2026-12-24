using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;
using WhisperLoom.App.ViewModels;
using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;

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

    /// <summary>
    /// Beim Neuaufbau ist eine Eingabe weggefallen (jetzt gesperrt oder für einen anderen Server gedacht): Hinweis zeigen, bis der
    /// Nutzer weitergeht.
    /// </summary>
    [ObservableProperty]
    private bool _inputDropped;

    private void OnLiveReloaded() => Dispatcher.UIThread.Post(Reload);

    /// <summary>Abgleich bzw. Verlassen der Firma; ohne neue Richtlinie bleibt der Assistent, wie er ist.</summary>
    private void OnManagementChanged() => Dispatcher.UIThread.Post(() =>
    {
        if (!ReferenceEquals(Settings.Policy, Settings.LivePolicy))
        {
            Reload();
        }
    });

    /// <summary>
    /// „Auf Firmenvorgabe zurücksetzen“ an einer Zeile. Beim Anbieter baut sich der Assistent danach neu auf: Er zeigte sonst weiter
    /// den alten Anbieter, und „Fertig“ schriebe ihn samt seinem Key zurück.
    /// </summary>
    private async Task ResetToDefaultAsync(SettingsViewModel settings, string path, Design.IManagedSource source)
    {
        var before = settings.Current;
        await settings.ResetToDefaultAsync(path, source);
        Status = settings.SaveStatus == Loc.Instance["Settings_Saved"] ? "" : settings.SaveStatus; // z. B. Key gelöscht oder gesperrt
        if (path == "stt.providerId" && !ReferenceEquals(before, settings.Current))
        {
            Reload(serverReset: true);
        }
    }

    private void Reload() => Reload(serverReset: false);

    /// <param name="serverReset">Der Nutzer hat den Server selbst zurückgesetzt: Seine Eingaben dazu gelten nicht mehr, ohne Hinweis.</param>
    private void Reload(bool serverReset)
    {
        // Fenster inzwischen zu (der Aufruf wartete im Dispatcher): nicht wieder an Controller und Firma anhängen.
        if (_disposed)
        {
            return;
        }
        _unfinishedServerUrl = false;
        CommitInput?.Invoke();
        var old = Settings;
        KeepUiLanguage(old); // vor dem Neuaufbau: die Auswahllisten nehmen ihre Texte beim Anlegen
        var fresh = old.ReopenWithEdits(stagePreset: _stageDefaultOpen && old.Stage.Value == _stageDefaultSet, serverReset,
            start => ShowsAddress(start, new LockMap(old.LivePolicy)), out var dropped);
        fresh.Local.TakeModelRows(old.Local); // ein laufender Download bleibt sichtbar und anhaltbar
        dropped |= !KeepServerInput(old, fresh) || (_unfinishedServerUrl && fresh.SttBaseUrl != old.SttBaseUrl)
            || (old.SttKey.Slot.IsHeld && !fresh.SttKey.Slot.IsHeld) || InputDropped;
        Use(fresh);
        dropped |= _unfinishedServerUrl && !(ShowServer && Steps.Contains(SetupStep.Recognition)); // verschwindet samt dem Feld
        old.SttKey.DropInput(); // erst jetzt: vorher hinge das Key-Feld noch daran und verlöre Fokus und Textmarke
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
        InputDropped = serverReset ? InputDropped : dropped;
    }

    /// <summary>
    /// Zeigt der Assistent mit diesem Stand das Adressfeld (Schritt Erkennung, online, eigener Server)? Nur dort kann der Nutzer
    /// eine abgelehnte Adresse ändern.
    /// </summary>
    private static bool ShowsAddress(WhisperLoomSettings s, LockMap editable) =>
        s.Engine != "offline" && ProviderCatalog.Find(s.Stt.ProviderId)?.NeedsUrl == true
        && VisibleSteps(editable, "online").Contains(SetupStep.Recognition);

    /// <summary>
    /// Das <c>reload</c> der App hat die gespeicherte Oberflächensprache gesetzt. Hat der Nutzer im Assistenten eine gewählt und
    /// ist sie nicht gesperrt, gilt sie weiter; Überspringen führt zur gespeicherten zurück.
    /// </summary>
    private void KeepUiLanguage(SettingsViewModel old)
    {
        var stored = SettingsStore.Desktop(old.Current).UiLanguage;
        var chosen = old.UiLanguage.Value != _uiLanguageBefore && !old.LivePolicy.IsLocked("desktop.uiLanguage");
        Loc.Instance.SetLanguage(chosen ? old.UiLanguage.Value : stored);
    }

    /// <summary>Neue Arbeitskopie anhängen und die Schritte nach ihrer Richtlinie neu bilden.</summary>
    private void Use(SettingsViewModel fresh)
    {
        var old = Settings;
        var addressChanged = fresh.SttBaseUrl != old.SttBaseUrl;
        Detach(old);
        Settings = fresh;
        Managed = ManagedFor(fresh);
        Attach(fresh);
        Hotkey.Clear();
        _uiLanguageBefore = SettingsStore.Desktop(fresh.Current).UiLanguage;
        _keysMoving = Task.WhenAll(_keysMoving, LoadKeysAsync(old, fresh));
        Steps = BuildSteps();
        if (addressChanged)
        {
            OnPropertyChanged(nameof(ServerUrl)); // nur dann: sonst verlöre das Feld eine halb getippte Adresse
        }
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
        OnPropertyChanged(nameof(ServerModel));
        RaiseServer();
    }
}
