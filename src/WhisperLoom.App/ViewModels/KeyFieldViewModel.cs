using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.ViewModels;

/// <summary>
/// Ein Key-Feld (UX-2, zielstruktur.md „Key-Feld“): Zustand als Satz mit Symbol („Key gespeichert“ / „Kein Key gespeichert“), nie
/// der Key, kein Aufdecken. Eine Hauptaktion je Zustand („Verbindung testen“ bzw. „Key eingeben …“), Nebenaktionen „Ersetzen …“
/// und „Löschen“. Löschen bietet „Rückgängig“ an, bis zur nächsten Aktion: dafür bleibt der gelöschte Key so lange im Speicher
/// (nur in diesem Objekt, nie angezeigt oder geloggt) und wird mit der nächsten Aktion vergessen.
/// </summary>
public sealed partial class KeyFieldViewModel : ObservableObject
{
    private readonly ISecretStore _store;
    private readonly IAccessChecker _checker;
    private readonly Func<AccessTarget> _target;
    private string? _deleted;
    private bool _leftBehind;
    private bool _acted;
    private bool _reading;

    /// <summary>Key mit festem Ziel (Eintrag): Er wird sofort gespeichert.</summary>
    public KeyFieldViewModel(string name, ISecretStore store, IAccessChecker checker, Func<(string ProviderId, string BaseUrl)> target)
        : this(name, store, checker, () => new AccessTarget(target().ProviderId, target().ProviderId, target().BaseUrl), null, null)
    {
    }

    /// <summary>Key eines Zugangs, dessen Anbieter und Adresse wechseln können (<see cref="AccessKeySlot"/>).</summary>
    internal KeyFieldViewModel(string name, ISecretStore store, IAccessChecker checker, Func<AccessTarget> target,
        Func<AccessTarget>? saved, Func<Func<Task>, Task>? queue, Func<bool>? savesAtOnce = null, Func<AccessTarget>? known = null,
        Func<bool>? locked = null)
    {
        Name = name;
        _store = store;
        _checker = checker;
        _target = target;
        Slot = new AccessKeySlot(name, store, target, saved, queue, savesAtOnce, known, locked);
    }

    /// <summary>Der Key, gebunden an den Anbieter, für den er eingegeben wurde.</summary>
    internal AccessKeySlot Slot { get; }

    /// <summary>Sprache gewechselt: Zustandssatz neu (die Ansicht meldet das, solange sie angezeigt wird – kein Abo, das das Modell hält).</summary>
    public void RefreshTexts() => OnPropertyChanged(nameof(StateText));

    /// <summary>Name im <see cref="ISecretStore"/> (<see cref="SecretNames"/>).</summary>
    public string Name { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StateText), nameof(CanDelete), nameof(CanReplace), nameof(ShowCheck), nameof(ShowEnter))]
    private bool _isSet;

    /// <summary>false = Key von IT festgelegt (Richtlinie): Ersetzen und Löschen ausgegraut, Prüfen bleibt.</summary>
    public bool Editable { get; init; } = true;

    /// <summary>An der angezeigten Adresse steht ein Fehler: Es gilt noch die alte, dorthin darf der neue Key nicht.</summary>
    internal Func<bool> AddressInvalid { get; init; } = () => false;

    /// <summary>Richtlinie für „Verbindung testen“ (<see cref="PolicySettings.AllowsTarget"/>).</summary>
    public PolicySettings Policy { get; init; } = PolicySettings.None;

    public bool CanDelete => IsSet && Editable;

    /// <summary>Vor dem Speichern eines eingegebenen Keys; der Einrichtungs-Assistent merkt sich, für welchen Server er war.</summary>
    internal Func<string, Task>? Saving { get; set; }

    /// <summary>„Key speichern“ oder „Löschen“ beginnt; der Einrichtungs-Assistent merkt sich, in welcher Arbeitskopie zuletzt.</summary>
    internal Action? Acting { get; set; }

    /// <summary>„Ersetzen …“ nur, wenn ein Key da ist (sonst ist „Key eingeben …“ die Hauptaktion).</summary>
    public bool CanReplace => IsSet && Editable;

    /// <summary>Hauptaktion bei gespeichertem Key: „Verbindung testen“ (Sekundärknopf).</summary>
    public bool ShowCheck => IsSet;

    /// <summary>Hauptaktion ohne Key: „Key eingeben …“ (Hauptknopf), solange die Eingabe nicht offen ist.</summary>
    public bool ShowEnter => !IsSet && !IsReplacing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEnter))]
    private bool _isReplacing;

    /// <summary>Eingabe beim Ersetzen; wird nach dem Speichern oder Abbrechen geleert.</summary>
    [ObservableProperty]
    private string _newValue = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    private string _status = "";

    /// <summary>„Rückgängig“ nach dem Löschen anbieten.</summary>
    [ObservableProperty]
    private bool _canUndo;

    public bool HasStatus => Status.Length > 0;

    /// <summary>Zustand als Satz; enthält nie den Key oder Teile davon.</summary>
    public string StateText => Loc.Instance[IsSet
        ? Slot.IsHeld ? "Key_State_Held" : "Key_State_Set"
        : Slot.IsElsewhere ? "Key_State_NotHere" : "Key_State_None"];

    public async Task LoadAsync()
    {
        try
        {
            var isSet = await Slot.PeekAsync() is not null;
            _reading = true;
            IsSet = isSet;
            _reading = false;
            OnPropertyChanged(nameof(StateText));
            if (IsSet && _leftBehind)
            {
                _leftBehind = false;
                Status = ""; // der neue Anbieter hat einen Key
            }
        }
        catch (Exception e) when (IsStoreError(e))
        {
            Status = Loc.Instance["Key_StoreError"];
        }
    }

    /// <summary>
    /// Neue Arbeitskopie: offene Eingabe aus dem Feld der alten übernehmen (nicht, wenn der Key jetzt Fest ist), dazu die Meldung;
    /// läuft dort noch „Verbindung testen“ oder ein Speichern, kommt das Ergebnis hier an. Liest die alte nur neu ein, zählt das
    /// hier nicht: Sie kennt weder einen hier wartenden Key noch eine hier vorgemerkte Löschung.
    /// </summary>
    internal void TakeInput(KeyFieldViewModel old)
    {
        if ((old.Slot.IsHeld, old.Slot.IsDeletePending) == (Slot.IsHeld, Slot.IsDeletePending))
        {
            Status = old.Status; // sonst „Key übernommen“ bzw. „wird gelöscht“, obwohl der neue Stand davon nichts mehr weiß
        }
        old.PropertyChanged += (_, e) =>
        {
            if (_acted)
            {
                return; // hier wurde seitdem gespeichert oder gelöscht: Das Ergebnis von dort ist überholt
            }
            if (e.PropertyName == nameof(Status))
            {
                Status = old.Status;
            }
            else if (e.PropertyName == nameof(IsSet) && !old._reading)
            {
                IsSet = old.IsSet;
            }
        };
        if (Editable)
        {
            IsReplacing = old.IsReplacing;
            NewValue = old.NewValue;
        }
    }

    /// <summary>Feld einer ersetzten Arbeitskopie: nichts behalten, weder die Eingabe noch einen gelöschten Key für „Rückgängig“.</summary>
    internal void DropInput()
    {
        Forget();
        CancelReplace();
    }

    [RelayCommand]
    private void Replace()
    {
        Forget();
        Status = "";
        NewValue = "";
        IsReplacing = true;
    }

    [RelayCommand]
    private async Task SaveKey()
    {
        Forget();
        if (AddressInvalid())
        {
            Status = Loc.Instance["Key_AddressFirst"];
            return;
        }
        var value = NewValue.Trim();
        var target = _target(); // beim Klick: Wählt der Nutzer während des Wartens einen anderen Anbieter, ginge der Key sonst an den
        NewValue = "";
        IsReplacing = false;
        if (value.Length > 0)
        {
            Act();
            await (Saving?.Invoke(value) ?? Task.CompletedTask);
        }
        if (value.Length > 0 && await StoreAsync(value, target))
        {
            // Fest-Ziel der Firma: gespeichert, aber unter Verwaltung nicht genutzt (W3-REST Befund 3, wie die CLI).
            Status = Loc.Instance[Slot.IsHeld ? "Key_Held"
                : _store is Management.CompanySecretStore company && company.OwnKeyUnusedHere(Name) ? "Key_SavedCompanyTarget" : "Key_Saved"];
        }
    }

    [RelayCommand]
    private void CancelReplace()
    {
        NewValue = "";
        IsReplacing = false;
    }

    [RelayCommand]
    private async Task Delete()
    {
        Forget();
        Act();
        try
        {
            // Nur der eigene Key ist umkehrbar: unter Firmen-Verwaltung liefert der Store beim Lesen ggf. den verteilten Firmen-Key,
            // Löschen trifft aber nur die eigenen Keys – Rückgängig darf ihn nie als eigenen Key abschreiben (Prüfer-Befund UX-2/1).
            var target = _target();
            var (current, result) = await Slot.DeleteAsync(target);
            if (Left(target))
            {
                return; // „Rückgängig“ gäbe den Key sonst dem neuen Anbieter
            }
            if (Slot.EndDelete())
            {
                await EndDeleteAsync(); // Adresse inzwischen zurückgestellt
                return;
            }
            // Zustand neu lesen: unter Verwaltung kann danach weiter ein Firmen-Key gelten (Nachprüfung B1).
            IsSet = await Slot.PeekAsync() is not null;
            OnPropertyChanged(nameof(StateText));
            Status = Loc.Instance[current is null && IsSet ? "Key_FromCompany" : result switch
            {
                KeyDeletion.WithSave => "Key_DeletedLater",
                KeyDeletion.StoredKept => "Key_NewDropped",
                _ => "Key_Deleted",
            }];
            _deleted = current;
            CanUndo = current is not null;
        }
        catch (Exception e) when (IsStoreError(e))
        {
            Status = Loc.Instance["Key_StoreError"];
        }
    }

    /// <summary>
    /// Die Vormerkung ist erledigt: Es gilt wieder der gespeicherte Key, oder das Speichern hat ihn herausgenommen. Die Meldung vom
    /// Löschen stimmt dann nicht mehr.
    /// </summary>
    internal Task EndDeleteAsync()
    {
        Forget();
        Status = "";
        return LoadAsync();
    }

    /// <summary>Gelöschten Key zurücklegen (nur direkt nach „Löschen“).</summary>
    [RelayCommand]
    private async Task Undo()
    {
        var value = _deleted;
        Forget();
        if (value is not null && await StoreAsync(value, _target(), undo: true))
        {
            Status = Loc.Instance["Key_Restored"];
        }
    }

    private void Act()
    {
        _acted = true;
        Acting?.Invoke();
    }

    /// <summary>Rückgängig verfällt: gelöschten Key vergessen (jede Aktion, und wenn die Ansicht verschwindet).</summary>
    public void Forget()
    {
        _deleted = null;
        CanUndo = false;
    }

    /// <summary>
    /// Anderer Anbieter gewählt: Der gespeicherte Key, eine offene Eingabe und „Rückgängig“ gehörten zu <paramref name="previous"/>
    /// (null = Eintrag mit eigenem Key; der Key dieses Zugangs stammt dann von einem noch früheren Anbieter).
    /// </summary>
    internal void ProviderSwitched(string? previous)
    {
        Forget();
        CancelReplace();
        _leftBehind = IsSet;
        Status = !IsSet ? "" : previous is null ? Loc.Instance["Key_OlderProvider"] : Loc.Instance.Format("Key_OtherProvider", previous);
        _ = LoadAsync();
    }

    /// <summary>Inzwischen steht ein anderer Anbieter da: Ergebnis und Meldung der laufenden Aktion gelten nicht für ihn.</summary>
    private bool Left(AccessTarget target) => _target().Choice != target.Choice;

    /// <summary>Ablage oder Zieldatei nicht erreichbar bzw. gerade gesperrt.</summary>
    internal static bool IsStoreError(Exception e) => e is IOException or UnauthorizedAccessException;

    private async Task<bool> StoreAsync(string value, AccessTarget target, bool undo = false)
    {
        try
        {
            if (undo)
            {
                if (!await Slot.UndoDeleteAsync(value, target))
                {
                    return false; // die Meldung „Key gelöscht.“ stimmt weiter
                }
            }
            else
            {
                await Slot.SetAsync(value, target);
            }
            if (Left(target))
            {
                return false;
            }
            IsSet = true;
            OnPropertyChanged(nameof(StateText)); // „gespeichert“ oder „noch nicht gespeichert“
            return true;
        }
        catch (Exception e) when (IsStoreError(e))
        {
            Status = Loc.Instance["Key_StoreError"];
            return false;
        }
    }

    [RelayCommand]
    private async Task Check()
    {
        Forget();
        if (AddressInvalid())
        {
            Status = Loc.Instance["Key_AddressFirst"];
            return;
        }
        Status = Loc.Instance["Access_Checking"];
        var target = _target();
        var (_, providerId, baseUrl) = target;
        string? key;
        try
        {
            key = await Slot.GetAsync(target);
        }
        catch (Exception e) when (IsStoreError(e))
        {
            Status = Loc.Instance["Key_StoreError"];
            return;
        }
        // Freigabeliste der IT gilt auch hier: sonst ginge der Key an eine eingetippte, nie gespeicherte Adresse.
        if (!Policy.AllowsTarget(providerId, baseUrl))
        {
            Status = Loc.Instance["Access_Policy"];
            return;
        }
        // W2: Ein Eintrag (custom:/local:) bekommt nur seinen eigenen Key, nie den Key eines Zugangs.
        if (providerId.Contains(':', StringComparison.Ordinal) && Name != SecretNames.ForProvider(providerId))
        {
            key = null;
        }
        var result = await _checker.CheckAsync(providerId, baseUrl, key, CancellationToken.None);
        if (Left(target))
        {
            return;
        }
        Status = result.StatusCode is { } code
            ? $"{Loc.Instance[result.MessageKey]} (HTTP {code})"
            : Loc.Instance[result.MessageKey];
    }
}
