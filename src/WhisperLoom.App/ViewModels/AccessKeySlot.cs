using WhisperLoom.App.Management;
using WhisperLoom.Core.Contracts;

namespace WhisperLoom.App.ViewModels;

/// <summary>
/// Key eines Key-Felds, gebunden an den Anbieter, für den er eingegeben wurde. Die Ablage kennt je Zugang nur einen Key, und
/// der gehört zum gespeicherten Anbieter. Zeigt das Fenster einen anderen, gilt der gespeicherte Key dort nicht, und ein neu
/// eingegebener wartet im Speicher (nur in diesem Objekt, nie angezeigt oder geloggt), bis Anbieter und Adresse gespeichert
/// sind. So geht ein Key nie an einen Anbieter, für den er nicht eingegeben wurde.
/// </summary>
/// <param name="shown">Anbieter und Adresse, die das Fenster gerade zeigt.</param>
/// <param name="saved">Gespeichertes Ziel des Zugangs; null = Key eines Eintrags, der immer zu diesem Eintrag gehört.</param>
/// <param name="queue">Reiht Zugriffe hinter laufendes Speichern ein (<see cref="SettingsViewModel.Pending"/>); null = sofort.</param>
internal sealed class AccessKeySlot(string name, ISecretStore store, Func<(string ProviderId, string BaseUrl)> shown,
    Func<KeyTarget>? saved = null, Func<Func<Task>, Task>? queue = null)
{
    /// <summary>Anbieter → Key, der nicht in der Ablage liegt (noch nicht gespeichert oder nach einem Wechsel herausgenommen).</summary>
    private readonly Dictionary<string, string> _held = new(StringComparer.Ordinal);
    private (string ProviderId, string Key)? _released;
    private bool _switched;

    /// <summary>Der Key des gezeigten Anbieters wartet noch auf das Speichern.</summary>
    public bool IsHeld => _held.ContainsKey(shown().ProviderId);

    /// <summary>Key des gezeigten Anbieters, ohne auf laufendes Speichern zu warten (nur für die Anzeige „gesetzt“).</summary>
    public Task<string?> PeekAsync() => ReadAsync(shown().ProviderId);

    /// <summary>Key, der an <paramref name="providerId"/> gehen darf; null = keiner.</summary>
    public Task<string?> GetAsync(string providerId) => Queued(() => ReadAsync(providerId));

    /// <returns>true = in der Ablage; false = wartet, bis <paramref name="target"/> gespeichert ist.</returns>
    public Task<bool> SetAsync(string value, (string ProviderId, string BaseUrl) target) => Queued(async () =>
    {
        if (saved is not null && !saved().Matches(target.ProviderId, target.BaseUrl))
        {
            _held[target.ProviderId] = value;
            return false;
        }
        await WriteAsync(value, target);
        _held.Remove(target.ProviderId);
        return true;
    });

    /// <summary>Löscht den Key dieses Anbieters. Rückgabe: der eigene Key für „Rückgängig“ (nie ein Firmen-Key), null = keiner.</summary>
    public Task<string?> DeleteAsync(string providerId) => Queued(async () =>
    {
        // Ein wartender Key ist der angezeigte; der gespeicherte gehört evtl. zu einer anderen Adresse und bleibt.
        if (_held.Remove(providerId, out var key) || !IsStored(providerId))
        {
            return key;
        }
        key = await Own.GetAsync(name, CancellationToken.None);
        await store.DeleteAsync(name, CancellationToken.None);
        return key;
    });

    /// <summary>Neue Arbeitskopie: einen wartenden Key mitnehmen, wenn sie dasselbe Ziel zeigt.</summary>
    public void TakeHeld(AccessKeySlot old)
    {
        var (providerId, baseUrl) = shown();
        if (old._held.TryGetValue(providerId, out var key) && old.Shown().Matches(providerId, baseUrl))
        {
            _held[providerId] = key;
        }
    }

    /// <summary>Vor dem Speichern: Wechselt der Anbieter, verlässt der Key des alten die Ablage.</summary>
    /// <param name="fits">Der gespeicherte Key war schon für <paramref name="next"/> gedacht (Firmen-Verwaltung): Er bleibt.</param>
    public async Task ReleaseAsync(KeyTarget next, bool fits)
    {
        var old = saved!().ProviderId;
        _switched = old != next.ProviderId;
        if (_switched && !fits && await Own.GetAsync(name, CancellationToken.None) is { } key)
        {
            await store.DeleteAsync(name, CancellationToken.None);
            _released = (old, key);
        }
    }

    /// <summary>Speichern gescheitert: Der alte Anbieter gilt weiter, sein Key kommt zurück.</summary>
    public async Task RestoreAsync()
    {
        if (_released is { } released)
        {
            await Own.SetAsync(name, released.Key, CancellationToken.None);
            _released = null;
        }
    }

    /// <summary>Nach dem Speichern: den wartenden Key des jetzt gespeicherten Anbieters ablegen, den des alten nur noch merken.</summary>
    /// <returns>true = die Anzeige „gesetzt“ kann sich geändert haben.</returns>
    public async Task<bool> StoreHeldAsync()
    {
        var changed = _switched;
        _switched = false;
        if (_released is { } released)
        {
            _held.TryAdd(released.ProviderId, released.Key);
            _released = null;
        }
        var target = shown();
        if (saved!().Matches(target.ProviderId, target.BaseUrl) && _held.TryGetValue(target.ProviderId, out var key))
        {
            await WriteAsync(key, target);
            _held.Remove(target.ProviderId);
            changed = true;
        }
        return changed;
    }

    private KeyTarget Shown()
    {
        var (providerId, baseUrl) = shown();
        return new KeyTarget(providerId, baseUrl);
    }

    /// <summary>Was wirklich gespeichert ist: Unter Firmen-Verwaltung liefert die Ablage beim Lesen evtl. den Firmen-Key.</summary>
    private ISecretStore Own => (store as CompanySecretStore)?.UserStore ?? store;

    private bool IsStored(string providerId) => saved is null || saved().ProviderId == providerId;

    private async Task<string?> ReadAsync(string providerId) =>
        _held.TryGetValue(providerId, out var key) ? key
        : IsStored(providerId) ? await store.GetAsync(name, CancellationToken.None)
        : null;

    /// <summary>Unter Firmen-Verwaltung gilt der Key für das Ziel, das der Nutzer gerade sieht (W2-FIX K-1).</summary>
    private Task WriteAsync(string value, (string ProviderId, string BaseUrl) target) =>
        store is CompanySecretStore company
            ? company.SetAsync(name, value, target, CancellationToken.None)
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
