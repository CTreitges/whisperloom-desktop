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

    /// <summary>Einstellungsfenster: nur der wartende Key ist weg, der gespeicherte gilt bei der gespeicherten Adresse weiter.</summary>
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
internal sealed class AccessKeySlot(string name, ISecretStore store, Func<AccessTarget> shown, Func<AccessTarget>? saved = null,
    Func<Func<Task>, Task>? queue = null, Func<bool>? savesAtOnce = null)
{
    /// <summary>Auswahl → was für sie statt der Ablage gilt.</summary>
    private readonly Dictionary<string, Held> _held = new(StringComparer.Ordinal);
    private (AccessTarget From, string Key)? _released;
    private AccessTarget? _deletedFrom;
    private bool _switched;

    /// <summary>
    /// Key, der so nicht in der Ablage liegt: wartet auf das Speichern oder wurde nach einem Wechsel herausgenommen. Null = hier
    /// gelöscht, die Ablage folgt mit dem Speichern.
    /// </summary>
    /// <param name="Home">
    /// Ziel, zu dem der Key aus der Ablage gehört. Ein herausgenommener Key gilt nur dort. Wurde nur ein wartender Key gelöscht,
    /// gilt der gespeicherte wieder, sobald das Fenster dieses Ziel zeigt (<see cref="EndDelete"/>). Null = jede Adresse der Auswahl.
    /// </param>
    private readonly record struct Held(string? Key, AccessTarget? Home = null);

    /// <summary>Der Key der gezeigten Auswahl wartet noch auf das Speichern.</summary>
    public bool IsHeld => HeldFor(shown()) is { Key: not null };

    /// <summary>Für das gezeigte Ziel gelöscht, die Ablage hat aber noch einen Key.</summary>
    public bool IsDeletePending => HeldFor(shown()) is { Key: null };

    /// <summary>Key der gezeigten Auswahl, ohne auf laufendes Speichern zu warten (nur für die Anzeige „gesetzt“).</summary>
    public Task<string?> PeekAsync() => ReadAsync(shown());

    /// <summary>Key, der an <paramref name="target"/> gehen darf; null = keiner.</summary>
    public Task<string?> GetAsync(AccessTarget target) => Queued(() => ReadAsync(target));

    /// <returns>true = in der Ablage; false = wartet, bis <paramref name="target"/> gespeichert ist.</returns>
    public Task<bool> SetAsync(string value, AccessTarget target) => Queued(() => PutAsync(value, target));

    /// <summary>
    /// Löscht den angezeigten Key: einen wartenden, sonst den der Ablage. Gilt dort ein anderes Ziel als gezeigt (abgelehnte
    /// Adresse, Änderung von außen), wäre „gelöscht“ sonst nur vorgemerkt, und der Key bliebe in Gebrauch.
    /// </summary>
    /// <returns>Key: der eigene für „Rückgängig“ (nie ein Firmen-Key), null = keiner.</returns>
    public Task<(string? Key, KeyDeletion Result)> DeleteAsync(AccessTarget target) => Queued(async () =>
    {
        var waiting = HeldFor(target)?.Key;
        var atOnce = savesAtOnce?.Invoke() == true;
        _deletedFrom = null;
        if (IsSaved(target) || (atOnce && waiting is null))
        {
            var own = waiting ?? await Own.GetAsync(name, CancellationToken.None);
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
        _held[target.Choice] = new Held(null, waiting is null ? null : saved!());
        return (waiting ?? stored, atOnce ? KeyDeletion.StoredKept : KeyDeletion.WithSave);
    });

    /// <summary>Adresse geändert: Zeigt das Fenster wieder das Ziel des gespeicherten Keys, gilt er; gelöscht war nur der neue.</summary>
    /// <returns>true = die Anzeige „gesetzt“ stimmt nicht mehr.</returns>
    public bool EndDelete()
    {
        var target = shown();
        return HeldFor(target) is { Key: null, Home: { } home } && home.Matches(target) && _held.Remove(target.Choice);
    }

    /// <summary>
    /// „Rückgängig“: Der Key kommt dorthin zurück, wo er lag. Zeigt das Fenster ein anderes Ziel als gespeichert, ginge er sonst
    /// später an dieses.
    /// </summary>
    /// <returns>false = inzwischen ist ein drittes Ziel gespeichert, der Key bleibt gelöscht.</returns>
    public Task<bool> UndoDeleteAsync(string value, AccessTarget target) => Queued(async () =>
    {
        if (_deletedFrom is not { } from || IsSaved(target))
        {
            await PutAsync(value, target);
            return true;
        }
        if (!saved!().Matches(from))
        {
            return false;
        }
        await Own.SetAsync(name, value, CancellationToken.None);
        return true;
    });

    /// <summary>Neue Arbeitskopie: einen wartenden Key mitnehmen, wenn sie dasselbe Ziel zeigt.</summary>
    public void TakeHeld(AccessKeySlot old)
    {
        var target = shown();
        if (old.IsShown(target) && old.HeldFor(target) is { } held)
        {
            _held[target.Choice] = held;
        }
    }

    /// <summary>Vor dem Speichern: Wechselt die Auswahl, verlässt der Key der alten die Ablage.</summary>
    /// <param name="fits">Der gespeicherte Key war schon für <paramref name="next"/> gedacht (Firmen-Verwaltung): Er bleibt.</param>
    public async Task ReleaseAsync(AccessTarget next, bool fits)
    {
        var old = saved!();
        _switched = old.Choice != next.Choice;
        if (_switched && !fits && await Own.GetAsync(name, CancellationToken.None) is { } key)
        {
            await store.DeleteAsync(name, CancellationToken.None);
            _released = (old, key);
        }
    }

    /// <summary>Speichern gescheitert: Die alte Auswahl gilt weiter, ihr Key kommt zurück.</summary>
    public async Task RestoreAsync()
    {
        if (_released is { } released)
        {
            await Own.SetAsync(name, released.Key, CancellationToken.None);
            _released = null;
        }
    }

    /// <summary>Nach dem Speichern: den wartenden Key der jetzt gespeicherten Auswahl ablegen, den der alten nur noch merken.</summary>
    /// <returns>true = die Anzeige „gesetzt“ kann sich geändert haben.</returns>
    public async Task<bool> StoreHeldAsync()
    {
        var changed = _switched;
        _switched = false;
        if (_released is { } released)
        {
            _held.TryAdd(released.From.Choice, new Held(released.Key, released.From));
            _released = null;
        }
        var target = shown();
        if (HeldFor(target) is { } held && (IsSaved(target) || (held is { Key: null, Home: null } && IsStored(target.Choice))))
        {
            await (held.Key is { } key ? WriteAsync(key, target) : store.DeleteAsync(name, CancellationToken.None));
            _held.Remove(target.Choice);
            changed = true;
        }
        return changed;
    }

    /// <summary>Was wirklich gespeichert ist: Unter Firmen-Verwaltung liefert die Ablage beim Lesen evtl. den Firmen-Key.</summary>
    private ISecretStore Own => (store as CompanySecretStore)?.UserStore ?? store;

    private bool IsShown(AccessTarget target) => shown().Matches(target);

    /// <summary>Genau dieses Ziel ist gespeichert.</summary>
    private bool IsSaved(AccessTarget target) => saved is null || saved().Matches(target);

    /// <summary>Der Key in der Ablage gehört zu dieser Auswahl (die Adresse kann noch ungespeichert geändert sein).</summary>
    private bool IsStored(string choice) => saved is null || saved().Choice == choice;

    /// <summary>Was für <paramref name="target"/> statt der Ablage gilt; null = nichts, es zählt die Ablage.</summary>
    private Held? HeldFor(AccessTarget target) =>
        _held.TryGetValue(target.Choice, out var held) && (held.Key is null || held.Home is null || held.Home.Matches(target)) ? held : null;

    private async Task<string?> ReadAsync(AccessTarget target) =>
        HeldFor(target) is { } held ? held.Key
        : IsStored(target.Choice) ? await store.GetAsync(name, CancellationToken.None)
        : null;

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
