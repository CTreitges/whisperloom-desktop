using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Services;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.ViewModels;

/// <summary>Eine Zeile der Import-Vorschau.</summary>
public sealed record ChangeRow(string Path, string Old, string New, bool Locked)
{
    public string Text => $"{Path}: {Old} → {New}" + (Locked ? "  (" + Loc.Instance["Policy_ByIt"] + ")" : "");
}

/// <summary>
/// Abschnitt Import/Export der Einstellungen. Import: Datei lesen → Vorschau als Diff-Liste → Übernehmen.
/// Die Dateiauswahl macht das Fenster; hier kommt nur der Text an. Keys und Richtlinie übernimmt nur
/// <c>WhisperLoom provision</c>, ein Export enthält beides nie. Lenkt der Import einen gespeicherten Key an ein neues Ziel,
/// steht das als Zeile in der Vorschau und der Key wird beim Übernehmen gelöscht.
/// </summary>
public sealed partial class SyncViewModel(DictationController controller, ISecretStore secrets) : ObservableObject
{
    public const string SuggestedFileName = "whisperloom-settings.json";

    private ImportPreview? _preview;
    private string? _json;

    public ObservableCollection<ChangeRow> Changes { get; } = [];

    [ObservableProperty] private string _status = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    private bool _canApply;

    /// <summary>Nach dem Übernehmen: das Einstellungsfenster muss neu laden (seine Kopie ist veraltet).</summary>
    public event Action? Applied;

    public string ExportJson() => SyncExport.ToJson(controller.Settings);

    public void ExportDone(string fileName) => Status = Loc.Instance.Format("Sync_Exported", fileName);

    /// <summary>Liest den Dateiinhalt und zeigt die Vorschau; übernommen wird erst mit <see cref="Apply"/>.</summary>
    public async Task Preview(string json)
    {
        Changes.Clear();
        _preview = null;
        CanApply = false;
        ImportPreview preview;
        try
        {
            var file = SyncDocument.Parse(json);
            var stored = await SyncCommands.StoredKeysAsync(secrets, CancellationToken.None, controller.Settings, SyncImport.ProviderKeyNames(file));
            preview = SyncImport.Preview(controller.Settings, file, controller.Policy, stored);
        }
        catch (SyncFormatException e) when (SyncCommands.RejectionText(e.Code) is { } text)
        {
            // FIX-CASE-KEYS: Köder-Name (Schreibweise, Punkt); Erkennung nur mit Metadaten.
            controller.Log.Event("import.rejected", ("reason", e.Code), ("verb", "preview"));
            Status = Loc.Instance["Sync_Invalid"] + " " + text;
            return;
        }
        catch (Exception e) when (e is SyncFormatException or NotSupportedException)
        {
            Status = Loc.Instance["Sync_Invalid"] + " " + e.Message;
            return;
        }
        foreach (var c in preview.Changes)
        {
            Changes.Add(new ChangeRow(c.Path, c.Old ?? "–", c.New ?? "–", c.Locked));
        }
        foreach (var d in preview.DroppedKeys)
        {
            Changes.Add(new ChangeRow("secrets." + d.Name, Loc.Instance["Sync_KeyStored"], Loc.Instance.Format("Sync_KeyDeleted", d.Target), false));
        }
        var lines = new List<string>();
        if (preview.Errors.Count > 0)
        {
            lines.Add(Loc.Instance["Sync_Invalid"]);
            lines.AddRange(preview.Errors);
        }
        else
        {
            lines.Add(Loc.Instance.Format("Sync_Preview", preview.Changes.Count(c => !c.Locked)));
        }
        // EXTRA-IMPORT-WARN: jede Import-Warnung einzeln und übersetzt; eine Core-Warnung ohne Art bleibt als Klartext
        // sichtbar, statt auf einen Pauschalsatz abgebildet zu werden.
        lines.AddRange(preview.ImportWarnings.Select(w => Loc.Instance[w.Kind switch
        {
            ImportWarningKind.SecretsIgnored => "Extra_SyncSecretsIgnored",
            ImportWarningKind.PolicyIgnored => "Extra_SyncPolicyIgnored",
            _ => "Extra_SyncManagementIgnored",
        }]));
        var known = preview.CustomModeWarnings.Select(w => w.Text).Concat(preview.ImportWarnings.Select(w => w.Text)).ToHashSet(StringComparer.Ordinal);
        lines.AddRange(preview.Warnings.Where(w => !known.Contains(w)));
        // X-3/X-4 (WD-FIXES): Warnungen zu eigenen Modi einzeln und übersetzt, dazu neue und geänderte Modi mit erster Zeile.
        lines.AddRange(preview.CustomModeChanges.Select(c =>
            Loc.Instance.Format(c.IsNew ? "Fix_SyncModeNew" : "Fix_SyncModeChanged", c.Name, c.FirstLine)));
        lines.AddRange(preview.CustomModeWarnings.Select(w => Loc.Instance.Format(w.Kind switch
        {
            CustomModeWarningKind.NotActivated => "Fix_SyncModeNotActivated",
            CustomModeWarningKind.ActiveMissing => "Fix_SyncModeActiveMissing",
            CustomModeWarningKind.ActiveEnded => "Folge_SyncModeActiveEnded", // Vertrag Nachtrag V9
            CustomModeWarningKind.UnlockEnabled => "Fix_SyncUnlockEnabled",
            _ => "Fix_SyncModeInstructionChanged",
        }, w.Mode)));
        lines.AddRange(preview.DroppedKeys.Select(d => d.EntryRemoved
            ? Loc.Instance.Format("Sync_KeyDropRemoved", d.Name)
            : Loc.Instance.Format("Sync_KeyDropWarning", d.Name, d.Target)));
        lines.AddRange(preview.EnterDisabled.Select(p => Loc.Instance.Format("Sync_EnterDisabled", p)));
        lines.AddRange(preview.DictationTargets.Select(t => Loc.Instance.Format("Sync_DictationTarget", t)));
        Status = string.Join("\n", lines);
        _preview = preview;
        _json = json;
        CanApply = preview.CanApply && preview.Changes.Any(c => !c.Locked);
    }

    [RelayCommand(CanExecute = nameof(CanApply))]
    public async Task Apply()
    {
        if (_preview is null || _json is null)
        {
            return;
        }
        CanApply = false;
        _preview = null;
        try
        {
            // Neu berechnen: Seit der Vorschau kann ein Key gespeichert worden sein, den der Import umlenkt.
            var file = SyncDocument.Parse(_json);
            var stored = await SyncCommands.StoredKeysAsync(secrets, CancellationToken.None, controller.Settings, SyncImport.ProviderKeyNames(file));
            var preview = SyncImport.Preview(controller.Settings, file, controller.Policy, stored);
            if (preview.Settings is not { } settings)
            {
                Status = string.Join("\n", [Loc.Instance["Sync_Invalid"], .. preview.Errors]);
                return;
            }
            // Erst die Keys: scheitert das Löschen, bleiben die Einstellungen wie vorher.
            await SyncCommands.DropKeysAsync(secrets, preview, CancellationToken.None);
            try
            {
                await controller.ApplySettingsAsync(settings);
                Status = Loc.Instance["Sync_Applied"];
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // FOLGE-SYNC-ERRORS (wie SettingsViewModel.ApplyAsync): Hat die App den Stand nicht übernommen, scheiterte schon das
                // Schreiben der Datei und nichts wurde importiert; sonst scheiterte erst das Löschen des Verlaufs.
                // Review 1: Umgelenkte Keys sind zu diesem Zeitpunkt schon gelöscht (Reihenfolge oben bleibt: ein Key geht nie an
                // ein neues Ziel); dann sagt die Meldung das, statt „nichts geändert“ zu behaupten.
                Status = ReferenceEquals(controller.Settings, settings) ? Loc.Instance["Settings_HistoryClearError"]
                    : preview.DroppedKeys.Count > 0
                        ? Loc.Instance.Format("Folge_SyncSaveFailedKeysDropped", string.Join(", ", preview.DroppedKeys.Select(d => d.Name)))
                        : Loc.Instance["Folge_SyncSaveFailed"];
            }
        }
        catch (IOException)
        {
            Status = Loc.Instance["Key_StoreError"];
            return;
        }
        Applied?.Invoke();
    }
}

/// <summary>
/// Sperren der Richtlinie für die Oberfläche: <c>IsEnabled="{Binding Editable[stt.providerId]}"</c>.
/// Die Richtlinie ändert sich nicht, solange das Fenster offen ist (Neuladen öffnet es neu).
/// </summary>
public sealed class LockMap(PolicySettings policy)
{
    public bool this[string path] => !policy.IsLocked(path);
}
