using System.Text.Json;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Management;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.ViewModels;

/// <summary>
/// „Auf Firmenvorgabe zurücksetzen“. Ein Key, der danach an ein neues Ziel ginge, gilt nicht mehr (wie beim Import, K1). Er verlässt
/// die Ablage vor dem Speichern, damit er das neue Ziel nie erreicht, und kommt zurück, wenn das Speichern scheitert oder abgelehnt
/// wird. Endgültig gelöscht ist er erst mit dem gelungenen Speichern.
/// </summary>
public sealed partial class SettingsViewModel
{
    /// <summary>„Auf Firmenvorgabe zurücksetzen“ (Quelle: <see cref="Design.IManagedSource.Reset"/>) und sofort speichern.</summary>
    public async Task ResetToDefaultAsync(string path, Design.IManagedSource source)
    {
        var reset = new ResetKeys(_secrets, AutoSave); // jetzt lesen: Ein Neuladen des Fensters schaltet AutoSave der alten Kopie ab
        await Pending;
        try
        {
            await ApplyAsync(() => ResetAddresses(_controller.Settings, source.Reset(_controller.Settings, path), source, reset.InWindow), reset);
        }
        catch (Exception e)
        {
            await RestoreKeysAsync(reset);
            if (e is not JsonException)
            {
                throw;
            }
            // Vorgabe mit falschem Typ aus einer policy.json, die eine ältere Version noch angenommen hat: nichts ändern.
            SaveStatus = Loc.Instance["Company_Err_config_invalid"];
        }
    }

    /// <summary>
    /// Ein zurückgesetzter Anbieter ist auch ein Wechsel: Statt der eigenen Adresse gilt die der Firma, sonst keine. Eine gesperrte
    /// Adresse bleibt stehen (wie in <see cref="SwitchProvider"/>). Im Assistenten geht das Modell mit, denn dort ist es nur beim
    /// eigenen Server zu sehen.
    /// </summary>
    private WhisperLoomSettings ResetAddresses(WhisperLoomSettings before, WhisperLoomSettings after, Design.IManagedSource source, bool inWindow)
    {
        foreach (var section in SecretNames.All.Select(ConfigApply.Section))
        {
            var (providerId, _, set) = ConfigApply.Access(after, section);
            if (providerId == ConfigApply.Access(before, section).ProviderId)
            {
                continue;
            }
            if (!LivePolicy.IsLocked(section + ".baseUrl"))
            {
                set(providerId, "");
                after = source.Reset(after, section + ".baseUrl");
            }
            if (!inWindow && section == "stt" && !LivePolicy.IsLocked("stt.model"))
            {
                after.Stt.Model = "";
                after = source.Reset(after, "stt.model");
            }
        }
        return after;
    }

    /// <summary>Meldung nach gelungenem Zurücksetzen (Schlüssel des Texts).</summary>
    private async Task<string> ResetStatusAsync(ResetKeys reset, WhisperLoomSettings before, WhisperLoomSettings after)
    {
        try
        {
            return reset.IsAnyGone(await StoredKeysAsync(before, after)) ? "Key_ResetRemoved" : "Settings_Saved";
        }
        catch (Exception e) when (KeyFieldViewModel.IsStoreError(e))
        {
            return "Key_StoreError"; // ob der Key noch da ist, lässt sich gerade nicht sagen
        }
    }

    /// <summary>
    /// Zurücksetzen gescheitert oder abgelehnt: Die Meldung sagt dazu, ob der Key noch da ist, den es gelöscht hätte. Das Fenster baut
    /// sich danach neu auf, ein nicht zurückgelegter Key ist also verloren.
    /// </summary>
    private async Task<string> ResetFailedAsync(ResetKeys reset, string text, WhisperLoomSettings before, WhisperLoomSettings after)
    {
        string? key;
        try
        {
            var stored = await StoredKeysAsync(before, after);
            key = reset.IsAnyGone(stored) ? "Key_ResetLost" : WouldLoseKey(before, after, stored) ? "Key_ResetKept" : null;
        }
        catch (Exception e) when (KeyFieldViewModel.IsStoreError(e))
        {
            key = reset.IsUnrestored ? "Key_ResetLost" : "Key_StoreError";
        }
        return key is null || text == Loc.Instance[key] ? text : text + Environment.NewLine + Loc.Instance[key];
    }

    /// <summary>Hätte das Zurücksetzen einen eigenen Key gelöscht? Ein gesperrter zählt nicht, den löscht es nie.</summary>
    private bool WouldLoseKey(WhisperLoomSettings before, WhisperLoomSettings after, IReadOnlyCollection<string> stored) =>
        KeyRoutes.Dropped(before, after, stored).Select(d => d.Name)
            .Concat(SecretNames.All.Where(n => stored.Contains(n) && TargetOf(before, n).Choice != TargetOf(after, n).Choice))
            .Any(n => !KeyPinned(n));

    private Task<IReadOnlyCollection<string>> StoredKeysAsync(WhisperLoomSettings before, WhisperLoomSettings after) =>
        ResetKeys.StoredAsync(_secrets, before, after);

    /// <summary>
    /// Keys, die beim Zurücksetzen die Ablage verlassen, auch die eigener Anbieter (dafür gibt es keinen <see cref="AccessKeySlot"/>).
    /// Die Werte stehen nur in diesem Objekt und nur, bis das Speichern entschieden ist.
    /// </summary>
    /// <param name="store">Key-Ablage der Arbeitskopie.</param>
    /// <param name="inWindow">Einstellungsfenster (true) oder Assistent.</param>
    private sealed class ResetKeys(ISecretStore store, bool inWindow)
    {
        public bool InWindow { get; } = inWindow;

        /// <summary>Ein gelöschter Key ließ sich nicht zurücklegen, weil die Ablage nicht mehr antwortete.</summary>
        public bool IsUnrestored { get; private set; }

        /// <summary>Was wirklich gespeichert ist, nie ein Key der Firma (<see cref="CompanySecretStore"/>).</summary>
        private readonly ISecretStore _own = (store as CompanySecretStore)?.UserStore ?? store;
        private readonly Dictionary<string, string> _taken = new(StringComparer.Ordinal);
        private readonly HashSet<string> _before = new(StringComparer.Ordinal);
        private readonly HashSet<string> _removed = new(StringComparer.Ordinal);
        private WhisperLoomSettings? _from;

        /// <summary>Namen der gespeicherten eigenen Keys, samt denen eigener Anbieter aus beiden Ständen.</summary>
        public static Task<IReadOnlyCollection<string>> StoredAsync(ISecretStore store, WhisperLoomSettings before, WhisperLoomSettings after) =>
            Cli.SyncCommands.StoredKeysAsync(store, CancellationToken.None, before, after.Providers.Custom.Select(c => ProvidersSettings.CustomPrefix + c.Id));

        /// <summary>Fehlt ein Key, der vor dem Zurücksetzen gespeichert war?</summary>
        public bool IsAnyGone(IReadOnlyCollection<string> stored) => _before.Except(stored).Any();

        /// <summary>Nimmt die Keys heraus, die mit <paramref name="next"/> an ein neues Ziel gingen (Host, Proxy, eigener Anbieter gleicher ID).</summary>
        /// <returns>false = einer davon ist gesperrt; dann bleiben alle liegen.</returns>
        public async Task<bool> TakeAsync(WhisperLoomSettings live, WhisperLoomSettings next, Func<string, bool> pinned)
        {
            var stored = await StoredAsync(store, live, next);
            _before.UnionWith(stored);
            var drops = KeyRoutes.Dropped(live, next, stored);
            if (drops.Any(d => pinned(d.Name)))
            {
                return false;
            }
            _from = live;
            foreach (var drop in drops)
            {
                if (await _own.GetAsync(drop.Name, CancellationToken.None) is { } key)
                {
                    _taken[drop.Name] = key; // vor dem Löschen: Scheitert es, sagt die Ablage selbst, ob er noch da ist
                    await _own.DeleteAsync(drop.Name, CancellationToken.None);
                    _removed.Add(drop.Name);
                }
            }
            return true;
        }

        /// <summary>
        /// Legt die Keys zurück. Nicht, wenn von außen inzwischen ein anderer Key oder ein Stand kam, der sie an ein anderes Ziel
        /// schickte.
        /// </summary>
        public async Task RestoreAsync(WhisperLoomSettings now)
        {
            foreach (var (name, key) in _taken.ToList())
            {
                _taken.Remove(name);
                try
                {
                    if ((ReferenceEquals(now, _from) || KeyRoutes.Dropped(_from!, now, [name]).Count == 0)
                        && await _own.GetAsync(name, CancellationToken.None) is null)
                    {
                        await _own.SetAsync(name, key, CancellationToken.None);
                    }
                }
                catch (Exception e) when (KeyFieldViewModel.IsStoreError(e))
                {
                    IsUnrestored |= _removed.Contains(name); // Die Meldung sagt, dass der Key fehlt. Die übrigen kommen trotzdem zurück.
                }
            }
        }
    }
}
