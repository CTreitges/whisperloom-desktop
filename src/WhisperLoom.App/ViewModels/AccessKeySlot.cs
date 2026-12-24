using WhisperLoom.App.Management;
using WhisperLoom.Core.Contracts;

namespace WhisperLoom.App.ViewModels;

/// <summary>Ziel eines Keys, wie es das Fenster zeigt bzw. wie es gespeichert ist.</summary>
/// <param name="Choice">
/// Auswahl, zu der der Key gehört: der Anbieter. „wie Erkennung“ ist eine eigene Auswahl, denn dort gilt die Adresse der Erkennung.
/// </param>
internal sealed record AccessTarget(string Choice, string ProviderId, string BaseUrl)
{
    public bool Matches(AccessTarget other) =>
        Choice == other.Choice && new KeyTarget(ProviderId, BaseUrl).Matches(other.ProviderId, other.BaseUrl);
}

/// <summary>Was „Löschen“ bewirkt hat; danach richtet sich die Meldung am Key-Feld.</summary>
internal enum KeyDeletion
{
    /// <summary>Der angezeigte Key ist weg und wird nicht mehr genutzt.</summary>
    Done,

    /// <summary>Assistent: Der gespeicherte Key verlässt die Ablage erst mit dem Speichern.</summary>
    WithSave,

    /// <summary>Nur der wartende Key ist weg, der gespeicherte gilt bei der gespeicherten Adresse weiter.</summary>
    StoredKept,
}

/// <summary>
/// Key eines Key-Felds, gebunden an die Auswahl, für die er eingegeben wurde. Die Ablage kennt je Zugang nur einen Key, und der
/// gehört zum gespeicherten Ziel. Zeigt das Fenster eine andere Auswahl, gilt der gespeicherte Key dort nicht, und ein neu
/// eingegebener wartet im Speicher (nur in diesem Objekt, nie angezeigt oder geloggt), bis Anbieter und Adresse gespeichert
/// sind. So geht ein Key nie an einen Anbieter, für den er nicht eingegeben wurde.
/// </summary>
/// <param name="shown">Ziel, das das Fenster gerade zeigt.</param>
/// <param name="saved">Gespeichertes Ziel des Zugangs; null = Key eines Eintrags, der immer zu diesem Eintrag gehört.</param>
/// <param name="queue">Reiht Zugriffe hinter laufendes Speichern ein (<see cref="SettingsViewModel.Pending"/>); null = sofort.</param>
/// <param name="savesAtOnce">Einstellungsfenster (<see cref="SettingsViewModel.AutoSave"/>): „Löschen“ gilt sofort, nicht erst mit „Fertig“.</param>
/// <param name="known">Gespeichertes Ziel, wie es das Fenster kennt; weicht das echte ab, kam es samt Key von außen (CLI, Abgleich).</param>
/// <param name="locked">Hat die IT den Key jetzt gesperrt? Dann gilt ihrer, ein wartender verfällt.</param>
internal sealed class AccessKeySlot(string name, ISecretStore store, Func<AccessTarget> shown, Func<AccessTarget>? saved = null,
    Func<Func<Task>, Task>? queue = null, Func<bool>? savesAtOnce = null, Func<AccessTarget>? known = null,
    Func<bool>? locked = null)
{
    /// <summary>Auswahl → was für sie statt der Ablage gilt.</summary>
    private readonly Dictionary<string, Held> _held = new(StringComparer.Ordinal);
    private (AccessTarget From, string Key)? _released;
    private AccessTarget? _deletedFrom;
    private (string Choice, Held Held)? _droppedNew;
    private bool _switched;

    /// <summary>
    /// Key, der so nicht in der Ablage liegt: wartet auf das Speichern oder wurde nach einem Wechsel herausgenommen. Null = hier
    /// gelöscht, die Ablage folgt mit dem Speichern.
    /// </summary>
    /// <param name="Home">
    /// Ziel, zu dem der Key aus der Ablage gehört. Ein herausgenommener Key gilt nur dort. Null = getippt, gilt für jede Adresse
    /// der Auswahl.
    /// </param>
    /// <param name="NewOnly">Gelöscht war nur ein wartender Key: Zeigt das Fenster wieder <paramref name="Home"/>, gilt der gespeicherte.</param>
    private readonly record struct Held(string? Key, AccessTarget? Home = null, bool NewOnly = false)
    {
        public override string ToString() => nameof(Held); // sonst stünde der Key darin
    }

    /// <summary>Der Key der gezeigten Auswahl wartet noch auf das Speichern.</summary>
    public bool IsHeld => HeldFor(shown()) is { Key: not null };

    /// <summary>Gelöscht, die Ablage folgt erst mit dem Speichern.</summary>
    public bool IsDeletePending => HeldFor(shown()) is { Key: null };

    /// <summary>Für das gezeigte Ziel gilt kein Key, für eine andere Adresse dieser Auswahl ist aber einer da (gespeichert oder gemerkt).</summary>
    public bool IsElsewhere => _held.ContainsKey(shown().Choice) && !IsHeld;

    /// <summary>Key der gezeigten Auswahl, ohne auf laufendes Speichern zu warten (nur für die Anzeige „gesetzt“).</summary>
    public Task<string?> PeekAsync() => ReadAsync(shown());

    /// <summary>Key, der an <paramref name="target"/> gehen darf; null = keiner.</summary>
    public Task<string?> GetAsync(AccessTarget target) => Queued(() => ReadAsync(target));

    /// <returns>true = in der Ablage; false = wartet, bis <paramref name="target"/> gespeichert ist.</returns>
    public Task<bool> SetAsync(string value, AccessTarget target) => Queued(() => PutAsync(value, target));

    /// <summary>
    /// Löscht den angezeigten Key: einen wartenden, sonst den der Ablage. Liegt neben dem wartenden ein anderer in der Ablage
    /// (Adresse geändert, Key eingegeben, Adresse zurückgestellt), bleibt der liegen. Gilt dort ein anderes Ziel als gezeigt
    /// (abgelehnte Adresse, Änderung von außen), wäre „gelöscht“ sonst nur vorgemerkt, und der Key bliebe in Gebrauch.
    /// </summary>
    /// <returns>Key: der eigene für „Rückgängig“ (nie ein Firmen-Key), null = keiner.</returns>
    public Task<(string? Key, KeyDeletion Result)> DeleteAsync(AccessTarget target)
    {
        var home = saved?.Invoke(); // beim Klick: Kommt vor der Antwort der Ablage ein anderes Ziel samt Key, gilt die Löschung dem nicht
        return Queued(() => DeleteAsync(target, home));
    }

    private async Task<(string? Key, KeyDeletion Result)> DeleteAsync(AccessTarget target, AccessTarget? home)
    {
        var waiting = HeldFor(target)?.Key;
        var atOnce = savesAtOnce?.Invoke() == true;
        _deletedFrom = null;
        _droppedNew = null;
        if (IsSaved(target) || (atOnce && waiting is null))
        {
            var kept = await Own.GetAsync(name, CancellationToken.None);
            if (home is not null && !saved!().Matches(home) && !IsSaved(target) && IsOutdated)
            {
                _held.Remove(target.Choice);
                return (waiting, KeyDeletion.Done); // inzwischen kam von außen ein anderes Ziel samt Key: Dem galt der Klick nicht
            }
            if (waiting is not null && kept is not null && kept != waiting && _held.Remove(target.Choice, out var dropped))
            {
                _droppedNew = (target.Choice, dropped);
                return (waiting, KeyDeletion.StoredKept);
            }
            var own = waiting ?? kept;
            await store.DeleteAsync(name, CancellationToken.None);
            _held.Remove(target.Choice);
            _deletedFrom = saved?.Invoke();
            return (own, KeyDeletion.Done);
        }
        if (!IsStored(target.Choice) || await Own.GetAsync(name, CancellationToken.None) is not { } stored)
        {
            _held.Remove(target.Choice);
            return (waiting, KeyDeletion.Done);
        }
        // Bis zum Speichern gilt noch die alte Adresse mit ihrem Key. War nur der neue Key gemeint, bleibt er dort auch danach.
        _held[target.Choice] = new Held(null, home, NewOnly: waiting is not null);
        return (waiting ?? stored, atOnce ? KeyDeletion.StoredKept : KeyDeletion.WithSave);
    }

    /// <summary>Adresse geändert: Zeigt das Fenster wieder das Ziel des gespeicherten Keys, gilt er; gelöscht war nur der neue.</summary>
    /// <returns>true = die Anzeige „gesetzt“ stimmt nicht mehr.</returns>
    public bool EndDelete()
    {
        var target = shown();
        return _held.TryGetValue(target.Choice, out var held) && held.NewOnly && held.Home!.Matches(target) && _held.Remove(target.Choice);
    }

    /// <summary>
    /// „Rückgängig“: Der Key kommt dorthin zurück, wo er lag. Zeigt das Fenster ein anderes Ziel als gespeichert, ginge er sonst
    /// später an dieses.
    /// </summary>
    /// <returns>false = inzwischen ist ein anderes Ziel gespeichert, der Key bleibt gelöscht.</returns>
    public Task<bool> UndoDeleteAsync(string value, AccessTarget target) => Queued(async () =>
    {
        if (_droppedNew is { } dropped && dropped.Choice == target.Choice)
        {
            _droppedNew = null;
            _held[target.Choice] = dropped.Held; // wartet wieder; in der Ablage liegt noch der andere
            return true;
        }
        if (_held.TryGetValue(target.Choice, out var held) && held is { Key: null, NewOnly: false })
        {
            return _held.Remove(target.Choice); // nur vorgemerkt: Der Key liegt noch in der Ablage
        }
        if (_deletedFrom is { } from && !saved!().Matches(from))
        {
            return false;
        }
        if (_deletedFrom is null || IsSaved(target))
        {
            await PutAsync(value, target);
        }
        else
        {
            await Own.SetAsync(name, value, CancellationToken.None);
        }
        return true;
    });

    /// <summary>
    /// Neue Arbeitskopie: einen wartenden Key mitnehmen, wenn sie dasselbe Ziel zeigt. Nicht, wenn die IT den Key inzwischen
    /// gesperrt hat, und keine Löschung, die einem anderen Key galt.
    /// </summary>
    public void TakeHeld(AccessKeySlot old)
    {
        var target = shown();
        if (!IsLocked && old.IsShown(target) && old.HeldFor(target) is { } held && !IsForeignDelete(held, saved!()))
        {
            _held[target.Choice] = held;
        }
    }

    /// <summary>
    /// In der alten Arbeitskopie endete ein Speichern oder Löschen erst nach dem Neuaufbau: Was dort jetzt gilt, gilt auch hier. Ein
    /// Key, der hier wartet, ist älter.
    /// </summary>
    /// <returns>false = gilt hier nicht: anderes Ziel, jetzt gesperrt, oder die Löschung galt einem anderen Key.</returns>
    public bool TakeLate(AccessKeySlot old)
    {
        var choice = old.ShownChoice;
        _held.Remove(choice);
        if (!old._held.TryGetValue(choice, out var late))
        {
            return true;
        }
        if (late.Key is not null)
        {
            TakeHeld(old);
        }
        else if (!IsLocked && !IsForeignDelete(late, saved!()))
        {
            _held[choice] = late; // auch bei anderer Adresse: Gemeint war der gespeicherte Key
        }
        return _held.ContainsKey(choice);
    }

    /// <summary>
    /// Vor dem Speichern: Wechselt die Auswahl, verlässt der Key der alten die Ablage. Ebenso ein Key, der von außen mit einem
    /// anderen Ziel kam, wenn das Fenster jetzt seine eigene Adresse darüber schreibt, und einer mit vorgemerkter Löschung oder
    /// wartendem Nachfolger, wenn die Adresse wechselt: Scheiterte die Ablage erst nach dem Speichern, ginge er sonst an die neue.
    /// </summary>
    /// <param name="fits">Der gespeicherte Key war schon für <paramref name="next"/> gedacht (Firmen-Verwaltung): Er bleibt.</param>
    /// <param name="pinned">Die IT hat den gespeicherten Key gesperrt: Er bleibt, und damit auch sein Ziel.</param>
    /// <returns>false = ein gesperrter Key bekäme ein anderes Ziel: nicht speichern (wie <c>SyncImport.Preview</c>).</returns>
    public async Task<bool> ReleaseAsync(AccessTarget next, bool fits, bool pinned)
    {
        var old = saved!();
        if (pinned && !old.Matches(next) && await Own.GetAsync(name, CancellationToken.None) is not null)
        {
            return false;
        }
        // Vor dem Speichern prüfen: Danach ist das gezeigte Ziel das gespeicherte, und der Key der IT ginge mit der Vormerkung.
        var dropped = _held.TryGetValue(next.Choice, out var held) && IsForeignDelete(held, old) && _held.Remove(next.Choice);
        var deleting = _held.TryGetValue(next.Choice, out held) && held is { Key: null, Home: { } home } && home.Matches(old);
        // Nur, wenn gespeichert wird, was das Fenster zeigt: Sonst (Zurücksetzen, neue Sperre) wartet der neue Key weiter.
        var replacing = IsShown(next) && HeldFor(next) is { Key: not null };
        var leaves = old.Choice != next.Choice || ((IsOutdated || deleting || replacing) && !old.Matches(next));
        _switched = leaves || dropped;
        if (leaves && !fits && await Own.GetAsync(name, CancellationToken.None) is { } key)
        {
            await store.DeleteAsync(name, CancellationToken.None);
            _released = (old, key);
        }
        return true;
    }

    /// <summary>
    /// Speichern gescheitert: Die alte Auswahl gilt weiter, ihr Key kommt zurück. Nicht, wenn von außen inzwischen ein anderes Ziel
    /// oder ein anderer Key kam.
    /// </summary>
    public async Task RestoreAsync()
    {
        if (_released is not { } released)
        {
            return;
        }
        if (!saved!().Matches(released.From))
        {
            Remember(released.Key, released.From);
        }
        else if (await Own.GetAsync(name, CancellationToken.None) is null)
        {
            await Own.SetAsync(name, released.Key, CancellationToken.None);
        }
        _released = null;
    }

    /// <summary>Nach dem Speichern: den wartenden Key der jetzt gespeicherten Auswahl ablegen, den der alten nur noch merken.</summary>
    /// <param name="deletions">false = vorgemerkte Löschungen bleiben vorgemerkt (Assistent: Sie gelten erst mit „Fertig“).</param>
    /// <returns>true = die Anzeige „gesetzt“ kann sich geändert haben.</returns>
    public async Task<bool> StoreHeldAsync(bool deletions = true)
    {
        var changed = _switched;
        _switched = false;
        if (_released is { } released)
        {
            Remember(released.Key, released.From);
            _released = null;
        }
        var target = shown();
        if (IsLocked && _held.Remove(target.Choice))
        {
            return true;
        }
        // Eine Vormerkung gilt auch, wenn die IT die gezeigte Adresse nicht zuließ: Gemeint war der Key des noch gespeicherten Ziels.
        if (HeldFor(target) is { } held && (deletions || held.Key is not null)
            && (IsSaved(target) || (held is { Key: null, NewOnly: false, Home: { } home } && saved!().Matches(home))))
        {
            if (held.Key is { } key)
            {
                await WriteAsync(key, target);
                _held.Remove(target.Choice);
            }
            else
            {
                var stored = held.NewOnly ? await Own.GetAsync(name, CancellationToken.None) : null;
                await store.DeleteAsync(name, CancellationToken.None);
                _held.Remove(target.Choice);
                if (stored is not null)
                {
                    Remember(stored, held.Home!); // gelöscht hat der Nutzer nur den neuen: zurück an der alten Adresse gilt der alte
                }
            }
            changed = true;
        }
        return changed;
    }

    /// <summary>Herausgenommenen Key für seine Auswahl merken; ein getippter oder ganz gelöschter Key geht vor.</summary>
    private void Remember(string key, AccessTarget from)
    {
        if (!_held.TryGetValue(from.Choice, out var held) || held is { NewOnly: true } or { Key: not null, Home: not null })
        {
            _held[from.Choice] = new Held(key, from);
        }
    }

    /// <summary>Was wirklich gespeichert ist: Unter Firmen-Verwaltung liefert die Ablage beim Lesen evtl. den Firmen-Key.</summary>
    private ISecretStore Own => (store as CompanySecretStore)?.UserStore ?? store;

    private bool IsLocked => locked?.Invoke() == true;

    /// <summary>Vorgemerkte Löschung, seit der von außen ein anderes Ziel samt Key kam: Gemeint war der vorige Key.</summary>
    private static bool IsForeignDelete(Held held, AccessTarget stored) => held is { Key: null, Home: { } home } && !home.Matches(stored);

    private string ShownChoice => shown().Choice;

    private bool IsShown(AccessTarget target) => shown().Matches(target);

    /// <summary>Genau dieses Ziel ist gespeichert.</summary>
    private bool IsSaved(AccessTarget target) => saved is null || saved().Matches(target);

    /// <summary>Der Key in der Ablage gehört zu dieser Auswahl (die Adresse kann noch ungespeichert geändert sein).</summary>
    private bool IsStored(string choice) => saved is null || saved().Choice == choice;

    /// <summary>Seit dem Öffnen kam von außen ein anderes Ziel: Der Key in der Ablage gehört dorthin, nicht zur gezeigten Adresse.</summary>
    private bool IsOutdated => known is not null && !saved!().Matches(known());

    /// <summary>Was für <paramref name="target"/> statt der Ablage gilt; null = nichts, es zählt die Ablage.</summary>
    private Held? HeldFor(AccessTarget target)
    {
        if (!_held.TryGetValue(target.Choice, out var held))
        {
            return null;
        }
        var home = held.Home?.Matches(target);
        return (held.Key is null ? !(held.NewOnly && home == true) : home != false) ? held : null;
    }

    /// <summary>
    /// Was die Ablage liefert, gilt nur, wenn sich währenddessen nichts geändert hat: Kam von außen ein anderes Ziel, gehört der Key
    /// dorthin; ein Key, der inzwischen hier wartet, und eine vorgemerkte Löschung gehen vor. Dann noch einmal entscheiden.
    /// </summary>
    private async Task<string?> ReadAsync(AccessTarget target)
    {
        while (true)
        {
            if (HeldFor(target) is { } held)
            {
                return held.Key;
            }
            if (!IsStored(target.Choice) || (!IsSaved(target) && IsOutdated))
            {
                return null;
            }
            var home = saved?.Invoke();
            var key = await store.GetAsync(name, CancellationToken.None);
            if (HeldFor(target) is null && (home is null || saved!().Matches(home)))
            {
                return key;
            }
        }
    }

    private async Task<bool> PutAsync(string value, AccessTarget target)
    {
        if (!IsSaved(target))
        {
            _held[target.Choice] = new Held(value);
            return false;
        }
        await WriteAsync(value, target);
        _held.Remove(target.Choice);
        return true;
    }

    /// <summary>Unter Firmen-Verwaltung gilt der Key für das Ziel, das der Nutzer gerade sieht (W2-FIX K-1).</summary>
    private Task WriteAsync(string value, AccessTarget target) =>
        store is CompanySecretStore company
            ? company.SetAsync(name, value, (target.ProviderId, target.BaseUrl), CancellationToken.None)
            : store.SetAsync(name, value, CancellationToken.None);

    /// <summary>Ein Fehler der Ablage kommt beim Aufrufer an, nicht in der Reihe: Sonst speicherte das Fenster danach nichts mehr.</summary>
    private async Task<T> Queued<T>(Func<Task<T>> work)
    {
        if (queue is null)
        {
            return await work();
        }
        var result = Task.FromResult(default(T)!);
        await queue(async () =>
        {
            result = work();
            await Task.WhenAny(result);
        });
        return await result;
    }
}
