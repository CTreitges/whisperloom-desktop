using WhisperLoom.App.Management;
using WhisperLoom.App.ViewModels;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Setup;

/// <summary>
/// Das Key-Feld speichert sofort, den Server der Erkennung erst „Fertig“. Fällt dieser Server beim Neuaufbau weg (Sperre,
/// Freigabeliste, Beitritt zur Firma), ginge der Key sonst an den Anbieter, der stattdessen gilt. Der Assistent merkt sich
/// darum den Key, den der Nutzer hier gespeichert hat, und nimmt ihn dann aus der Ablage.
/// </summary>
public sealed partial class SetupViewModel
{
    private SavedKey? _savedKey;

    /// <summary>Key-Feld (je Arbeitskopie eines), in dem der Nutzer zuletzt „Key speichern“ oder „Löschen“ gewählt hat.</summary>
    private KeyFieldViewModel? _lastKeyField;

    /// <summary>Eine abgelehnte Adresse ist beim Abschließen weggefallen; gilt, bis der Abschluss ihren Key geprüft hat.</summary>
    private bool _addressDropped;

    /// <summary>Adresse, die der Assistent statt der weggefallenen eingesetzt hat.</summary>
    private string _addressAfterDrop = "";

    /// <summary>Im Assistenten gespeicherter Key; nur im Speicher, nie angezeigt oder geloggt.</summary>
    /// <param name="targets">Ziele (Origins), für die der Nutzer ihn eingegeben hat.</param>
    /// <param name="before">Key, der vor dem Assistenten gespeichert war; null = keiner.</param>
    /// <param name="beforeTargets">Ziele, an die <paramref name="before"/> ging.</param>
    private sealed class SavedKey(string value, IReadOnlySet<string> targets, string? before, IReadOnlySet<string> beforeTargets)
    {
        public string Value { get; } = value;

        public IReadOnlySet<string> Targets { get; } = targets;

        public string? Before { get; } = before;

        public IReadOnlySet<string> BeforeTargets { get; } = beforeTargets;

        /// <summary>Der Server ist weggefallen: Der Key muss aus der Ablage, auch wenn sie gerade nicht erreichbar ist.</summary>
        public bool ServerGone { get; set; }
    }

    /// <summary>Vor dem Speichern im Key-Feld (<see cref="KeyFieldViewModel.Saving"/>).</summary>
    private async Task RememberKeyAsync(SettingsViewModel settings, string value)
    {
        var targets = KeyTargets(settings);
        var beforeTargets = KeyRoutes.OriginsOf(settings.Current, SecretNames.Stt);
        string? stored = null;
        try
        {
            stored = await OwnKeys(settings).GetAsync(SecretNames.Stt, CancellationToken.None);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Ablage nicht erreichbar: Das Speichern meldet es gleich selbst.
        }
        // Zum zweiten Mal gespeichert: „vorher“ bleibt der Key von vor dem Assistenten.
        _savedKey = _savedKey is { } last && last.Value == stored
            ? new SavedKey(value, targets, last.Before, last.BeforeTargets)
            : new SavedKey(value, targets, stored, beforeTargets);
    }

    /// <summary>
    /// Gilt statt des Servers, den <paramref name="shown"/> zeigt, jetzt ein anderer, für den der gespeicherte Key nicht gedacht
    /// war: Key aus der Ablage nehmen. Der von vor dem Assistenten kommt zurück, wenn wieder sein Server gilt.
    /// </summary>
    /// <param name="now">Ziele, an die der Key der Erkennung jetzt ginge.</param>
    /// <returns>false = Ablage nicht erreichbar, der Key liegt noch dort.</returns>
    private async Task<bool> TakeBackKeyAsync(SettingsViewModel shown, IReadOnlySet<string> now)
    {
        if (shown.SttKey.SaveKeyCommand.ExecutionTask is { } saving)
        {
            await Task.WhenAny(saving); // läuft das Speichern noch, liegt der Key erst danach in der Ablage
        }
        if (_savedKey is not { } key || now.IsSubsetOf(key.Targets))
        {
            return true;
        }
        if (shown.SttKey.Slot.IsHeld || shown.LivePolicy.IsLocked("secrets." + SecretNames.Stt))
        {
            return true; // wartet noch und lag nie in der Ablage, oder die IT hat ihn gesperrt: Dort liegt dann ihrer, auch bei gleichem Wert
        }
        key.ServerGone |= _addressDropped || !now.IsSubsetOf(KeyTargets(shown));
        if (!key.ServerGone)
        {
            return true; // der Nutzer hat den Server selbst geändert, nicht der Neuaufbau
        }
        try
        {
            var store = OwnKeys(shown);
            if (await store.GetAsync(SecretNames.Stt, CancellationToken.None) != key.Value)
            {
                return true; // die IT hat ihn schon ersetzt oder gelöscht
            }
            await (key.Before is { } before && now.IsSubsetOf(key.BeforeTargets)
                ? store.SetAsync(SecretNames.Stt, before, CancellationToken.None)
                : store.DeleteAsync(SecretNames.Stt, CancellationToken.None));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Vor „Fertig“ und „Später fortsetzen“: Eine abgelehnte Adresse, deren Feld nicht mehr zu sehen ist, wird nicht gespeichert.
    /// Der Key, der für sie gedacht war, geht mit.
    /// </summary>
    private void DropHiddenAddress()
    {
        if (ShowServer)
        {
            // Nach einem gescheiterten Speichern wieder zu sehen. Hat der Nutzer sie seitdem neu eingegeben, gehört ihr Key dazu; zur
            // eingesetzten alten Adresse gehört er nicht.
            _addressDropped &= Settings.SttBaseUrl == _addressAfterDrop;
            return;
        }
        if (!Settings.DropRejectedAddress())
        {
            return;
        }
        (_addressDropped, _addressAfterDrop) = (true, Settings.SttBaseUrl);
        OnPropertyChanged(nameof(ServerUrl));
    }

    /// <summary>„Fertig“ und „Später fortsetzen“: Hat das Speichern den Server wegen einer neuen Sperre nicht übernommen, geht sein Key mit.</summary>
    private async Task<bool> TakeBackKeyAfterSaveAsync(SettingsViewModel saved)
    {
        var done = await TakeBackKeyAsync(saved, KeyRoutes.OriginsOf(saved.Current, SecretNames.Stt));
        _addressDropped &= !done;
        return done;
    }

    /// <summary>Neuaufbau, der noch einen Key mitnimmt oder zurücknimmt; „Fertig“ und „Später fortsetzen“ warten darauf.</summary>
    private Task _keysMoving = Task.CompletedTask;

    /// <returns>false = der Assistent ist inzwischen zu; nichts mehr speichern.</returns>
    private async Task<bool> KeysMovedAsync()
    {
        while (!_keysMoving.IsCompleted)
        {
            await Task.WhenAny(_keysMoving); // währenddessen kann der nächste Neuaufbau kommen
        }
        return !_disposed;
    }

    /// <summary>Key-Felder der neuen Arbeitskopie füllen, nachdem der Key eines weggefallenen Servers aus der Ablage ist.</summary>
    private async Task LoadKeysAsync(SettingsViewModel old, SettingsViewModel fresh)
    {
        var moving = MoveKeyAsync(old, fresh, _keysMoving);
        _keysMoving = Task.WhenAll(_keysMoving, moving); // ohne das Lesen für die Anzeige: Darauf muss „Fertig“ nicht warten
        if (await moving)
        {
            await Settings.LoadKeysAsync(); // nach einem weiteren Neuaufbau nicht mehr „fresh“
        }
        await fresh.LoadKeysAsync();
    }

    /// <returns>true = in der neuen Kopie kann ein nachgeholter Key oder eine nachgeholte Löschung liegen.</returns>
    private async Task<bool> MoveKeyAsync(SettingsViewModel old, SettingsViewModel fresh, Task earlier)
    {
        var targets = KeyTargets(fresh);
        var saving = old.SttKey.SaveKeyCommand.ExecutionTask is { IsCompleted: false };
        var deleting = old.SttKey.DeleteCommand.ExecutionTask is { IsCompleted: false } delete ? delete : Task.CompletedTask;
        var late = saving || !deleting.IsCompleted;
        await Task.WhenAny(earlier); // schreibt „Key speichern“ dort noch, läge der Key jetzt noch nicht in der Ablage
        await TakeBackKeyAsync(old, targets); // Ablage nicht erreichbar: LoadKeysAsync meldet es, der Abschluss holt es nach
        await Task.WhenAny(deleting);
        if (!late || _disposed)
        {
            return false;
        }
        TakeLateKey(old.SttKey);
        return true;
    }

    /// <summary>
    /// Beim Neuaufbau las „Key speichern“ oder „Löschen“ noch die Ablage (Secret Service), das Ergebnis kam also nicht mit. Jetzt
    /// nachholen, außer der Nutzer hat danach in einer neueren Kopie gespeichert oder gelöscht.
    /// </summary>
    private void TakeLateKey(KeyFieldViewModel from)
    {
        from.Forget(); // „Rückgängig“ gibt es hier nicht mehr: den gelöschten Key nicht länger im Speicher behalten
        if (from != _lastKeyField)
        {
            return;
        }
        var to = Settings.SttKey;
        if (!to.Slot.TakeLate(from.Slot))
        {
            InputDropped |= from.Slot.IsHeld; // anderer Server oder jetzt gesperrt
            to.Status = ""; // „Key übernommen“ bzw. „wird gelöscht“ stimmt nicht mehr
        }
    }

    /// <summary>Ziele des Keys der Erkennung mit dem Server, den die Arbeitskopie zeigt.</summary>
    private static IReadOnlySet<string> KeyTargets(SettingsViewModel settings)
    {
        var shown = SettingsJson.Deserialize(SettingsJson.Serialize(settings.Current));
        (shown.Stt.ProviderId, shown.Stt.BaseUrl) = (settings.SttProvider.Value, settings.SttBaseUrl);
        return KeyRoutes.OriginsOf(shown, SecretNames.Stt);
    }

    /// <summary>Die eigenen Keys des Nutzers: Unter Firmen-Verwaltung liefert die Ablage beim Lesen evtl. den der Firma.</summary>
    private static ISecretStore OwnKeys(SettingsViewModel settings) =>
        (settings.SecretStore as CompanySecretStore)?.UserStore ?? settings.SecretStore;
}
