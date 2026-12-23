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

/// <summary>
/// Key eines Key-Felds, gebunden an die Auswahl, für die er eingegeben wurde. Die Ablage kennt je Zugang nur einen Key, und der
/// gehört zum gespeicherten Ziel. Zeigt das Fenster eine andere Auswahl, gilt der gespeicherte Key dort nicht, und ein neu
/// eingegebener wartet im Speicher (nur in diesem Objekt, nie angezeigt oder geloggt), bis Anbieter und Adresse gespeichert
/// sind. So geht ein Key nie an einen Anbieter, für den er nicht eingegeben wurde.
/// </summary>
/// <param name="shown">Ziel, das das Fenster gerade zeigt.</param>
/// <param name="saved">Gespeichertes Ziel des Zugangs; null = Key eines Eintrags, der immer zu diesem Eintrag gehört.</param>
/// <param name="queue">Reiht Zugriffe hinter laufendes Speichern ein (<see cref="SettingsViewModel.Pending"/>); null = sofort.</param>
internal sealed class AccessKeySlot(string name, ISecretStore store, Func<AccessTarget> shown, Func<AccessTarget>? saved = null,
    Func<Func<Task>, Task>? queue = null)
{
    /// <summary>
    /// Auswahl → Key, der so nicht in der Ablage liegt: wartet auf das Speichern oder wurde nach einem Wechsel herausgenommen.
    /// null = hier gelöscht, die Ablage folgt mit dem Speichern.
    /// </summary>
    private readonly Dictionary<string, string?> _held = new(StringComparer.Ordinal);
    private (string Choice, string Key)? _released;
    private bool _switched;

    /// <summary>Der Key der gezeigten Auswahl wartet noch auf das Speichern.</summary>
    public bool IsHeld => _held.GetValueOrDefault(shown().Choice) is not null;

    /// <summary>Key der gezeigten Auswahl, ohne auf laufendes Speichern zu warten (nur für die Anzeige „gesetzt“).</summary>
    public Task<string?> PeekAsync() => ReadAsync(shown().Choice);

    /// <summary>Key, der an das Ziel von <paramref name="choice"/> gehen darf; null = keiner.</summary>
    public Task<string?> GetAsync(string choice) => Queued(() => ReadAsync(choice));

    /// <returns>true = in der Ablage; false = wartet, bis <paramref name="target"/> gespeichert ist.</returns>
    public Task<bool> SetAsync(string value, AccessTarget target) => Queued(async () =>
    {
        if (!IsSaved(target))
        {
            _held[target.Choice] = value;
            return false;
        }
        await WriteAsync(value, target);
        _held.Remove(target.Choice);
        return true;
    });

    /// <summary>Löscht den angezeigten Key. Rückgabe: der eigene Key für „Rückgängig“ (nie ein Firmen-Key), null = keiner.</summary>
    public Task<string?> DeleteAsync(AccessTarget target) => Queued(async () =>
    {
        var waiting = _held.TryGetValue(target.Choice, out var key);
        if (!IsStored(target.Choice))
        {
            _held.Remove(target.Choice);
            return key;
        }
        if (!waiting)
        {
            key = await Own.GetAsync(name, CancellationToken.None);
        }
        if (IsSaved(target))
        {
            await store.DeleteAsync(name, CancellationToken.None);
            _held.Remove(target.Choice);
        }
        else
        {
            _held[target.Choice] = null; // bis zum Speichern gilt noch die alte Adresse mit ihrem Key
        }
        return key;
    });

    /// <summary>Neue Arbeitskopie: einen wartenden Key mitnehmen, wenn sie dasselbe Ziel zeigt.</summary>
    public void TakeHeld(AccessKeySlot old)
    {
        var target = shown();
        if (old._held.TryGetValue(target.Choice, out var key) && old.IsShown(target))
        {
            _held[target.Choice] = key;
        }
    }

    /// <summary>Vor dem Speichern: Wechselt die Auswahl, verlässt der Key der alten die Ablage.</summary>
    /// <param name="fits">Der gespeicherte Key war schon für <paramref name="next"/> gedacht (Firmen-Verwaltung): Er bleibt.</param>
    public async Task ReleaseAsync(AccessTarget next, bool fits)
    {
        var old = saved!().Choice;
        _switched = old != next.Choice;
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
            _held.TryAdd(released.Choice, released.Key);
            _released = null;
        }
        var target = shown();
        if (saved!().Matches(target) && _held.TryGetValue(target.Choice, out var key))
        {
            await (key is null ? store.DeleteAsync(name, CancellationToken.None) : WriteAsync(key, target));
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

    private async Task<string?> ReadAsync(string choice) =>
        _held.TryGetValue(choice, out var key) ? key
        : IsStored(choice) ? await store.GetAsync(name, CancellationToken.None)
        : null;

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
