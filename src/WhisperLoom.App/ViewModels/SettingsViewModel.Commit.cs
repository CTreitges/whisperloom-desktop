using System.Runtime.CompilerServices;
using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.ViewModels;

/// <summary>
/// Sofort speichern (W2-UI1): jede gültige Änderung überträgt nur die geänderten Pfade auf den aktuellen Stand der App
/// (<see cref="SettingsMerge"/>), damit Änderungen anderer Stellen erhalten bleiben. Commits laufen nacheinander.
/// </summary>
public sealed partial class SettingsViewModel
{
    private readonly Func<WhisperLoomSettings?, SettingsViewModel> _reopen;
    private WhisperLoomSettings _baseline;
    private IReadOnlyList<string> _policyErrorPaths = [];
    private bool _historyOffPending;

    /// <summary>Einstellungsfenster: jede gültige Änderung gilt sofort. Aus (Assistent): erst <see cref="Save"/>.</summary>
    public bool AutoSave { get; set; }

    /// <summary>Letzter laufender Commit (Tests und Schließen warten darauf).</summary>
    public Task Pending { get; private set; } = Task.CompletedTask;

    /// <summary>Neue Arbeitskopie vom aktuellen Stand der App (z. B. nach „Auf Firmenvorgabe zurücksetzen“).</summary>
    public SettingsViewModel Reopen() => Reopen(null);

    private SettingsViewModel Reopen(WhisperLoomSettings? start)
    {
        var fresh = _reopen(start);
        fresh.Company = Company;
        fresh.OpenVersions = OpenVersions;
        fresh.OpenSetup = OpenSetup;
        foreach (var (field, old) in fresh.AccessKeyFields.Zip(AccessKeyFields))
        {
            field.Slot.TakeHeld(old.Slot);
        }
        return fresh;
    }

    /// <summary>Öffnet das Fenster „Version wählen“ (W3-CHAN); null in Tests ohne App.</summary>
    public Action? OpenVersions { get; set; }

    /// <summary>Öffnet den Einrichtungs-Assistenten (Einstellungen › System, UX-2); null in Tests ohne App.</summary>
    public Action? OpenSetup { get; set; }

    /// <summary>Firmen-Anbindung für die Seite „Firma“ (W2-ENR); null ohne Server-Anbindung (Tests).</summary>
    public Management.ManagementService? Company { get; set; }

    /// <summary>Richtlinie der App jetzt; weicht sie von <see cref="Policy"/> ab, ist die Arbeitskopie veraltet (Abgleich, Verlassen).</summary>
    internal PolicySettings LivePolicy => _controller.Policy;

    /// <summary>
    /// Die App hat Einstellungen und Richtlinie neu aus den Dateien gelesen (<see cref="DictationController.SettingsReloaded"/>):
    /// die Arbeitskopie ist veraltet. Der Controller lebt länger als das Fenster – wer sich anhängt, hängt sich wieder ab.
    /// </summary>
    internal event Action? LiveReloaded
    {
        add => _controller.SettingsReloaded += value;
        remove => _controller.SettingsReloaded -= value;
    }

    /// <summary>Verlauf an/aus. Im Fenster fragt „aus“ erst nach (<see cref="HistoryOffPending"/>), denn es löscht den Verlauf.</summary>
    public bool HistoryEnabled
    {
        get => !_historyOffPending && _s.History.Enabled;
        set
        {
            if (AutoSave && !value && _s.History.Enabled)
            {
                HistoryOffPending = true;
                return;
            }
            HistoryOffPending = false;
            SetPlain(() => _s.History.Enabled = value);
        }
    }

    /// <summary>Rückfrage „Verlauf löschen?“ sichtbar.</summary>
    public bool HistoryOffPending
    {
        get => _historyOffPending;
        private set
        {
            if (SetProperty(ref _historyOffPending, value))
            {
                OnPropertyChanged(nameof(HistoryEnabled));
            }
        }
    }

    [RelayCommand]
    private void ConfirmHistoryOff()
    {
        HistoryOffPending = false;
        SetPlain(() => _s.History.Enabled = false);
        OnPropertyChanged(nameof(HistoryEnabled));
    }

    [RelayCommand]
    private void CancelHistoryOff() => HistoryOffPending = false;

    /// <summary>Aktueller Stand der App (nicht die Arbeitskopie).</summary>
    internal WhisperLoomSettings Current => _controller.Settings;

    /// <summary>„Auf Firmenvorgabe zurücksetzen“ (Quelle: <see cref="Design.IManagedSource.Reset"/>) und sofort speichern.</summary>
    public async Task ResetToDefaultAsync(string path, Design.IManagedSource source)
    {
        await Pending;
        WhisperLoomSettings Next() => ResetAddresses(_controller.Settings, source.Reset(_controller.Settings, path), source);
        var before = _controller.Settings;
        WhisperLoomSettings after;
        try
        {
            after = KeepLockedServers(before, Next(), LivePolicy); // was wirklich gespeichert wird: Sonst ginge ein Key umsonst
        }
        catch (JsonException)
        {
            // Vorgabe mit falschem Typ aus einer policy.json, die eine ältere Version noch angenommen hat: nichts ändern.
            SaveStatus = Loc.Instance["Company_Err_config_invalid"];
            return;
        }
        // W2-FIX (Prüfer-Befund 1): Die Vorgabe kann ein anderes Ziel haben (Host, eigener Anbieter gleicher ID, Proxy). Eigene
        // Keys, die danach neu dorthin gingen, verwerfen wie beim Import (K1).
        Task<IReadOnlyCollection<string>> StoredAsync() => Cli.SyncCommands.StoredKeysAsync(_secrets, CancellationToken.None, before,
            after.Providers.Custom.Select(c => ProvidersSettings.CustomPrefix + c.Id));
        var stored = await StoredAsync();
        var drops = KeyRoutes.Dropped(before, after, stored);
        if (drops.Any(d => KeyPinned(d.Name)))
        {
            SaveStatus = Loc.Instance["Key_LockedTarget"]; // ein gesperrter Key wird nicht gelöscht, auch nicht für die Vorgabe
            return;
        }
        foreach (var drop in drops)
        {
            await _secrets.DeleteAsync(drop.Name, CancellationToken.None);
        }
        await ApplyAsync(Next, async () =>
        {
            try
            {
                return stored.Except(await StoredAsync()).Any() ? "Key_ResetRemoved" : "Settings_Saved";
            }
            catch (Exception e) when (KeyFieldViewModel.IsStoreError(e))
            {
                return "Key_StoreError"; // ob der Key noch da ist, lässt sich gerade nicht sagen
            }
        });
    }

    /// <summary>Gültige Änderung an der Kopie: im Fenster sofort speichern.</summary>
    internal void Touch()
    {
        if (_ready && AutoSave)
        {
            _ = Enqueue(CommitAsync);
        }
    }

    /// <summary>Speichern und Zugriffe auf die Key-Ablage laufen nacheinander.</summary>
    private Task Enqueue(Func<Task> work)
    {
        return Pending = Run(Pending);

        async Task Run(Task previous)
        {
            await Task.WhenAny(previous); // ein früherer Fehler hält spätere Änderungen nicht auf
            await work();
        }
    }

    /// <summary>Schreibt ohne Prüfung, meldet die Eigenschaft und speichert.</summary>
    private void SetPlain(Action write, [CallerMemberName] string? property = null)
    {
        write();
        OnPropertyChanged(property);
        Touch();
    }

    /// <summary>Gültig → schreiben und speichern; ungültig → nur Fehler am Pfad, die Kopie bleibt (Eingabe bleibt stehen).</summary>
    private void SetChecked(string path, string value, Func<string, string?> check, Action<string> write, [CallerMemberName] string? property = null)
    {
        var error = check(value);
        Errors.Set(path, error);
        if (error is null)
        {
            write(value);
            OnPropertyChanged(property);
            Touch();
        }
    }

    private async Task CommitAsync()
    {
        var candidate = BuildResult();
        var changed = SettingsMerge.Changed(_baseline, candidate);
        if (changed.Count == 0)
        {
            return;
        }
        if (await ApplyAsync(() => SettingsMerge.Apply(_controller.Settings, candidate, WithTargets(changed))))
        {
            _baseline = candidate;
            _seen.Clear();
        }
    }

    /// <summary>Auswahlen und Unterseiten in die Kopie schreiben; Ergebnis ist eine eigenständige Kopie.</summary>
    private WhisperLoomSettings BuildResult()
    {
        // Während RefreshProviders kann die Auswahl kurz null sein: dann gilt der Stand der Kopie.
        _s.Stt.ProviderId = SttProvider?.Value ?? _s.Stt.ProviderId;
        _s.SttFallback.ProviderId = SttFallbackProvider?.Value ?? _s.SttFallback.ProviderId;
        _s.Llm.ProviderId = LlmProvider?.Value ?? _s.Llm.ProviderId;
        _s.LlmFallback.ProviderId = LlmFallbackProvider?.Value ?? _s.LlmFallback.ProviderId;
        _s.Language = Language.Value;
        _s.Refine.Stage = Stage.Value;
        _s.History.Size = HistorySize;
        _desktop.ProxyMode = ProxyMode.Value;
        _desktop.Output = Output.Value;
        _desktop.Microphone = Microphone.Value;
        _desktop.UiLanguage = UiLanguage.Value;
        _desktop.InsertMode = InsertMode.Value;
        Hotkeys.Apply();
        Profiles.Apply();
        SettingsStore.SetDesktop(_s, _desktop);
        Local.Apply();
        return SettingsJson.Deserialize(SettingsJson.Serialize(_s));
    }

    /// <summary>
    /// Wie ein Import: gesperrte Felder bleiben, fester Verlauf gilt, nicht freigegebene Anbieter werden abgelehnt. Es gilt die
    /// Richtlinie der App jetzt, nicht die beim Öffnen: Die IT kann sie bei offenem Fenster ändern.
    /// </summary>
    /// <param name="build">Neuer Stand auf der Grundlage dessen, was die App gerade hat.</param>
    /// <param name="savedStatus">Meldung nach gelungenem Speichern; null = „Gespeichert“.</param>
    private async Task<bool> ApplyAsync(Func<WhisperLoomSettings> build, Func<Task<string>>? savedStatus = null)
    {
        WhisperLoomSettings result;
        while (true)
        {
            var (live, policy) = (_controller.Settings, LivePolicy);
            result = build();
            if (policy.IsActive)
            {
                var preview = SyncImport.ApplyPolicy(live, KeepLockedServers(live, result, policy), policy);
                ShowPolicyErrors(preview.Errors);
                if (!preview.CanApply)
                {
                    SaveStatus = string.Join(Environment.NewLine, preview.Errors);
                    return false;
                }
                result = preview.Settings!;
            }
            if (await ReleaseKeysAsync(result) is { } error)
            {
                SaveStatus = Loc.Instance[error];
                return false;
            }
            if (ReferenceEquals(live, _controller.Settings) && ReferenceEquals(policy, LivePolicy))
            {
                break;
            }
            // Während die Key-Ablage antwortete (Secret Service), kam ein reload oder Abgleich: Der berechnete Stand überschriebe
            // dessen Werte und Sperren. Also neu berechnen und neu prüfen.
            await RestoreKeysAsync();
        }
        // Nur bei geänderter Oberflächensprache umschalten: sonst setzte jeder Sofort-Commit „Wie System“ neu auf die OS-Sprache.
        var uiLanguage = SettingsStore.Desktop(result).UiLanguage;
        var uiLanguageChanged = uiLanguage != SettingsStore.Desktop(_controller.Settings).UiLanguage;
        string status;
        try
        {
            await _controller.ApplySettingsAsync(result);
            status = "Settings_Saved";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Hat die App den Stand nicht übernommen, scheiterte schon das Schreiben der Datei: dann gilt nichts, und die
            // nächste Änderung muss diese mitschreiben (Basis bleibt). Sonst scheiterte erst das Löschen des Verlaufs (TS-WFLAKY).
            if (!ReferenceEquals(_controller.Settings, result))
            {
                await RestoreKeysAsync();
                SaveStatus = Loc.Instance["Settings.SaveFailed"];
                return false;
            }
            status = "Settings_HistoryClearError";
        }
        // FOLGE-SYNC-ERRORS: Sprache erst umschalten, wenn der neue Stand gilt (gescheitertes Schreiben lässt sie stehen).
        // Nur bei geänderter Oberflächensprache: sonst setzte jeder Sofort-Commit „Wie System“ neu auf die OS-Sprache.
        if (uiLanguageChanged)
        {
            Loc.Instance.SetLanguage(uiLanguage);
        }
        if (!await StoreHeldKeysAsync())
        {
            status = "Key_StoreError";
        }
        else if (status == "Settings_Saved" && savedStatus is not null)
        {
            status = await savedStatus();
        }
        SaveStatus = Loc.Instance[status];
        return true;
    }

    /// <summary>Verstöße („stt.baseUrl: …“) als Inline-Fehler am Pfad.</summary>
    private void ShowPolicyErrors(IReadOnlyList<string> errors)
    {
        foreach (var path in _policyErrorPaths)
        {
            Errors.Set(path, null);
        }
        _policyErrorPaths = [.. errors.Select(PathOf).Distinct()];
        foreach (var path in _policyErrorPaths)
        {
            Errors.Set(path, Loc.Instance["Validation_Policy"]);
        }
    }

    private static string PathOf(string error) => error.Split(':')[0].Trim();
}
