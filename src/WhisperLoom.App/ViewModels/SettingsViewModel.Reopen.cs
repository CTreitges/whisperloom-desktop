using WhisperLoom.App.Services;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.ViewModels;

/// <summary>
/// Neue Arbeitskopie, ohne ungespeicherte Eingaben zu verlieren: Der Einrichtungs-Assistent speichert erst am Ende. Ändert die
/// IT währenddessen Einstellungen oder Sperren (<see cref="LiveReloaded"/>), gelten seine Eingaben auf dem neuen Stand weiter.
/// </summary>
public sealed partial class SettingsViewModel
{
    private const string ModelFilesPath = "offline.customModels";

    /// <summary>Gehören zusammen: Adresse und Modell gelten nur für den Anbieter, für den sie eingegeben wurden.</summary>
    private static readonly string[] ServerPaths = ["stt.providerId", "stt.baseUrl", "stt.model"];

    /// <summary>Gehören zusammen: Eine gewählte Stufe beendet den eigenen Modus (<see cref="EndCustomOnStageChange"/>).</summary>
    private static readonly string[] ModePaths = ["refine.stage", "refine.customActive"];

    /// <summary>
    /// Wie <see cref="Reopen()"/>, dazu die ungespeicherten Änderungen dieser Kopie, soweit die Richtlinie der App sie nicht
    /// sperrt. Sie bleiben ungespeichert: erst <see cref="Save"/> schreibt sie.
    /// </summary>
    /// <param name="stagePreset">Die Stufe hat der Assistent vorgewählt, nicht der Nutzer: Ein neuer Modus der IT geht vor.</param>
    internal SettingsViewModel ReopenWithEdits(bool stagePreset)
    {
        var clean = Reopen();
        var live = clean._baseline;
        var edited = BuildResult();
        var kept = SettingsMerge.Changed(_baseline, edited).ToHashSet(StringComparer.Ordinal);
        if (stagePreset && SettingsMerge.Changed(_baseline, live).Any(ModePaths.Contains))
        {
            kept.ExceptWith(ModePaths);
        }
        foreach (var group in (string[][])[ServerPaths, ModePaths])
        {
            if (kept.Overlaps(group))
            {
                kept.UnionWith(group);
            }
        }
        kept.RemoveWhere(LivePolicy.IsLocked);
        if (!kept.Contains("stt.providerId") && live.Stt.ProviderId != edited.Stt.ProviderId)
        {
            kept.ExceptWith(ServerPaths); // Anbieter jetzt Fest: die Adresse des abgewählten Servers gilt nicht für ihn
        }
        if (kept.Count == 0)
        {
            return clean;
        }
        var start = SettingsMerge.Apply(live, edited, kept);
        if (kept.Contains(ModelFilesPath))
        {
            // Die Liste ist ein Blatt: nur das Entfernen übernehmen (mehr kann der Assistent nicht), nicht die alte Liste.
            var removed = _baseline.Offline.CustomModels.Where(m => !Has(edited, m)).ToList();
            start.Offline.CustomModels = [.. live.Offline.CustomModels.Where(m => !removed.Any(r => Same(r, m)))];
        }
        if (start.Offline.Model.StartsWith(OfflineSettings.CustomModelPrefix, StringComparison.Ordinal)
            && start.Offline.CustomModels.All(m => OfflineSettings.CustomModelPrefix + m.Name != start.Offline.Model))
        {
            start.Offline.Model = live.Offline.Model; // die gewählte Datei gibt es nicht mehr
        }
        var fresh = Reopen(start);
        fresh._baseline = live;
        return fresh;
    }

    private static bool Has(WhisperLoomSettings s, CustomWhisperModel model) => s.Offline.CustomModels.Any(m => Same(m, model));

    private static bool Same(CustomWhisperModel a, CustomWhisperModel b) => a.Name == b.Name && a.Path == b.Path;
}
