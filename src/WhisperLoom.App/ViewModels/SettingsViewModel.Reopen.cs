using WhisperLoom.App.Services;
using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.ViewModels;

/// <summary>
/// Neue Arbeitskopie, ohne ungespeicherte Eingaben zu verlieren: Der Einrichtungs-Assistent speichert erst am Ende. Ändert die
/// IT währenddessen Einstellungen oder Sperren (<see cref="LiveReloaded"/>), gelten seine Eingaben auf dem neuen Stand weiter.
/// </summary>
public sealed partial class SettingsViewModel
{
    private const string ProviderPath = "stt.providerId";
    private const string AddressPath = "stt.baseUrl";
    private const string ModelPath = "stt.model";
    private const string StagePath = "refine.stage";
    private const string OwnModePath = "refine.customActive";
    private const string ModelFilesPath = "offline.customModels";

    /// <summary>Der Server der Erkennung: Adresse und Modell gelten nur für den Anbieter, für den sie eingegeben wurden.</summary>
    private static readonly string[] ServerPaths = [ProviderPath, AddressPath, ModelPath];

    /// <summary>
    /// Wie <see cref="Reopen()"/>, dazu die ungespeicherten Änderungen dieser Kopie, soweit die Richtlinie der App sie zulässt.
    /// Sie bleiben ungespeichert: erst <see cref="Save"/> schreibt sie.
    /// </summary>
    /// <param name="stagePreset">Die Stufe hat der Assistent vorgewählt, nicht der Nutzer: Ein neuer Modus der IT geht vor.</param>
    /// <param name="dropped">Mindestens eine Eingabe des Nutzers gilt nicht mehr (gesperrt bzw. passt nicht zum neuen Stand).</param>
    internal SettingsViewModel ReopenWithEdits(bool stagePreset, out bool dropped)
    {
        var live = Reopen()._baseline;
        var edited = BuildResult();
        var changed = SettingsMerge.Changed(_baseline, edited).ToHashSet(StringComparer.Ordinal);
        if (stagePreset && (LivePolicy.IsLocked(StagePath) || SettingsMerge.Changed(_baseline, live).Any(p => p is StagePath or OwnModePath)))
        {
            changed.ExceptWith([StagePath, OwnModePath]);
        }
        if (edited.Stt.BaseUrl.Length == 0 && live.Stt.BaseUrl != _baseline.Stt.BaseUrl)
        {
            changed.Remove(AddressPath); // geleert, um neu zu tippen: keine Wahl gegen die neue Adresse der IT
        }
        var kept = changed.Where(p => p != ModelFilesPath).ToHashSet(StringComparer.Ordinal);
        KeepOneServer(kept, edited.Stt, live.Stt);
        if (LivePolicy.IsLocked(StagePath))
        {
            kept.Remove(OwnModePath);
        }
        else if (kept.Contains(StagePath))
        {
            kept.Add(OwnModePath); // eine gewählte Stufe beendet den eigenen Modus (EndCustomOnStageChange)
        }
        kept.RemoveWhere(LivePolicy.IsLocked);

        var removed = _baseline.Offline.CustomModels.Where(m => !Has(edited, m)).ToList();
        var start = Merged();
        if (kept.Overlaps(ServerPaths) && !ServerAccepted(start))
        {
            // „Fertig“ scheiterte daran, und der Schritt Erkennung ist evtl. nicht mehr da, um es zu ändern.
            kept.ExceptWith(ServerPaths);
            start = Merged();
        }
        var fresh = Reopen(start);
        fresh._baseline = live;
        dropped = changed.Where(p => p != ModelFilesPath).Intersect(SettingsMerge.Changed(edited, start)).Any() || removed.Any(m => Has(start, m))
            || (changed.Contains(StagePath) && start.Refine.CustomActive.Length > 0); // ein fester eigener Modus hebelt die Stufe aus
        return fresh;

        WhisperLoomSettings Merged()
        {
            var merged = SettingsMerge.Apply(live, edited, kept);
            RemoveModelFiles(merged, live, removed);
            return merged;
        }
    }

    /// <summary>
    /// Nach dem Neuaufbau gilt ein Server ganz, der des Nutzers oder der der IT. Sonst gingen Diktate und Key an eine Adresse, für
    /// die sie nicht gedacht waren. Bei demselben Server zählt jede Änderung für sich.
    /// </summary>
    private void KeepOneServer(HashSet<string> kept, SttSettings edited, SttSettings live)
    {
        var otherProvider = edited.ProviderId != live.ProviderId;
        var otherAddress = edited.BaseUrl != live.BaseUrl;
        if ((otherProvider && kept.Contains(ProviderPath)) || (otherAddress && kept.Contains(AddressPath)))
        {
            // Der Nutzer hat einen anderen Server gewählt als jetzt die IT. Ein festes Modell gehört zum Server der IT, wenn sie
            // auch einen gesetzt hat; sonst gilt es für die getippte Adresse mit.
            var addressOfTheIt = live.BaseUrl != _baseline.Stt.BaseUrl;
            var blocked = (otherProvider && ServerPaths.Any(LivePolicy.IsLocked))
                || (otherAddress && (LivePolicy.IsLocked(AddressPath) || (addressOfTheIt && LivePolicy.IsLocked(ModelPath))));
            if (blocked)
            {
                kept.ExceptWith(ServerPaths);
            }
            else
            {
                kept.UnionWith(ServerPaths);
            }
        }
        else if (otherProvider)
        {
            kept.ExceptWith(ServerPaths); // nur die IT hat den Anbieter gewechselt: ein getipptes Modell gehört zum alten
        }
    }

    /// <summary>Nimmt das Speichern den Server an? Mit Richtlinie wie <see cref="ApplyAsync"/>; einen Eintrag muss es immer noch geben.</summary>
    private bool ServerAccepted(WhisperLoomSettings start) =>
        (!IsEntry(start.Stt.ProviderId) || ProviderDirectory.For(start).All.Any(p => p.Id == start.Stt.ProviderId))
        && (!LivePolicy.IsActive || SyncImport.ApplyPolicy(_controller.Settings, start, LivePolicy).CanApply);

    /// <summary>
    /// Die Liste eigener Whisper-Dateien ist ein Blatt: nur das Entfernen übernehmen (mehr kann der Assistent nicht), nie die alte
    /// Liste. Eine gewählte Datei, die es nicht mehr gibt, weicht dem Modell der IT; die Datei, die gilt, bleibt in der Liste.
    /// </summary>
    private void RemoveModelFiles(WhisperLoomSettings start, WhisperLoomSettings live, List<CustomWhisperModel> removed)
    {
        if (start.Offline.Model.StartsWith(OfflineSettings.CustomModelPrefix, StringComparison.Ordinal) && !start.Offline.CustomModels.Any(m => Selected(start, m)))
        {
            start.Offline.Model = live.Offline.Model;
        }
        if (!LivePolicy.IsLocked(ModelFilesPath))
        {
            start.Offline.CustomModels.RemoveAll(m => removed.Any(r => Same(r, m)) && !Selected(start, m));
        }
    }

    private static bool Selected(WhisperLoomSettings s, CustomWhisperModel model) => s.Offline.Model == OfflineSettings.CustomModelPrefix + model.Name;

    private static bool Has(WhisperLoomSettings s, CustomWhisperModel model) => s.Offline.CustomModels.Any(m => Same(m, model));

    private static bool Same(CustomWhisperModel a, CustomWhisperModel b) => a.Name == b.Name && a.Path == b.Path;
}
