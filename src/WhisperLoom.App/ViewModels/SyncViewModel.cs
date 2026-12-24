using System.Collections.ObjectModel;
using System.Text.Encodings.Web;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Services;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Settings;
using WhisperLoom.Core.Text;

namespace WhisperLoom.App.ViewModels;

/// <summary>Eine Zeile der Import-Vorschau.</summary>
public sealed record ChangeRow(string Path, string Old, string New, bool Locked, bool HiddenDiffers = false)
{
    /// <summary>
    /// Eine Zeile Anzeige; Feldnamen und Werte stammen aus der fremden Datei. Ein Unterschied nur in Leerraum oder unsichtbaren
    /// Zeichen bleibt erkennbar.
    /// </summary>
    public string Text => VisibleText.OneLine($"{ShownPath}: {ShowSpaces(Old)} → {ShowSpaces(New)}")
        + (HiddenDiffers ? "  " + Loc.Instance["Sync_HiddenDiffers"] : "")
        + (Locked ? "  (" + Loc.Instance["Policy_ByIt"] + ")" : "");

    /// <summary>Die Feldnamen der App sind sichtbares ASCII ohne Leerzeichen; jeder andere steht als JSON-Text da (wie die Werte).</summary>
    private string ShownPath => Path.All(c => c is > ' ' and <= '~' and not '"')
        ? Path : $"\"{ShowSpaces(JavaScriptEncoder.Default.Encode(Path))}\"";

    /// <summary>Mehrere Leerzeichen am Stück als <c>\u0020</c>; anderen Leerraum schreibt JSON-Text schon so.</summary>
    private static string ShowSpaces(string json) => json.Replace("  ", @"\u0020\u0020", StringComparison.Ordinal);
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

    /// <summary>Datei der gezeigten Vorschau; null = keine.</summary>
    private string? _json;

    /// <summary>Meldungstext der gezeigten Vorschau (<see cref="Status"/> kann inzwischen etwas anderes sagen).</summary>
    private string _shownText = "";

    /// <summary>Wann <see cref="PreviewChanged"/> erschien (Zeitstempel von <see cref="Time"/>).</summary>
    private long _changedAt;

    /// <summary>So lange zählt nach <see cref="PreviewChanged"/> kein Klick: Ein Doppelklick schriebe sonst, was niemand gelesen hat.</summary>
    internal static readonly TimeSpan ReadTime = TimeSpan.FromSeconds(1);

    /// <summary>Zeitquelle für <see cref="ReadTime"/>; Tests setzen eine steuerbare Uhr.</summary>
    internal TimeProvider Time { get; set; } = TimeProvider.System;

    public ObservableCollection<ChangeRow> Changes { get; } = [];

    [ObservableProperty] private string _status = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyCommand))]
    private bool _canApply;

    /// <summary>„Übernehmen“ hat nichts geschrieben, weil der Import nicht mehr der gezeigten Vorschau entsprach; die neue steht da.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChangedHint))]
    private bool _previewChanged;

    /// <summary>Hinweis zu <see cref="PreviewChanged"/>, sonst leer: Screenreader sagen einen Text an, wenn er sich ändert.</summary>
    public string ChangedHint => PreviewChanged ? Loc.Instance["Sync_PreviewChanged"] : "";

    /// <summary>Nach dem Übernehmen: das Einstellungsfenster muss neu laden (seine Kopie ist veraltet).</summary>
    public event Action? Applied;

    public string ExportJson() => SyncExport.ToJson(controller.Settings);

    public void ExportDone(string fileName) => Status = Loc.Instance.Format("Sync_Exported", fileName);

    /// <summary>Liest den Dateiinhalt und zeigt die Vorschau; übernommen wird erst mit <see cref="Apply"/>.</summary>
    public async Task Preview(string json)
    {
        Changes.Clear();
        _json = null;
        CanApply = false;
        PreviewChanged = false;
        try
        {
            var preview = await ComputeAsync(json);
            Show(json, preview, Rows(preview), Text(preview));
        }
        catch (SyncFormatException e) when (SyncCommands.RejectionText(e.Code) is { } text)
        {
            // FIX-CASE-KEYS: Köder-Name (Schreibweise, Punkt); Erkennung nur mit Metadaten.
            controller.Log.Event("import.rejected", ("reason", e.Code), ("verb", "preview"));
            Status = Loc.Instance["Sync_Invalid"] + " " + text;
        }
        catch (Exception e) when (e is SyncFormatException or NotSupportedException)
        {
            Status = Loc.Instance["Sync_Invalid"] + " " + VisibleText.OneLine(e.Message);
        }
    }

    /// <summary>Was der Import beim aktuellen Stand der App ergäbe (Einstellungen, Richtlinie, gespeicherte Keys).</summary>
    private async Task<ImportPreview> ComputeAsync(string json)
    {
        var file = SyncDocument.Parse(json);
        var stored = await SyncCommands.StoredKeysAsync(secrets, CancellationToken.None, controller.Settings, SyncImport.ProviderKeyNames(file));
        return DesktopSection.Check(SyncImport.Preview(controller.Settings, file, controller.Policy, stored), file);
    }

    private void Show(string json, ImportPreview preview, List<ChangeRow> rows, string text)
    {
        Changes.Clear();
        foreach (var row in rows)
        {
            Changes.Add(row);
        }
        Status = text;
        _shownText = text;
        _json = json;
        CanApply = preview.CanApply && preview.Changes.Any(c => !c.Locked);
    }

    private static List<ChangeRow> Rows(ImportPreview preview) =>
    [
        .. preview.Changes.Select(c => new ChangeRow(c.Path, c.Old ?? "–", c.New ?? "–", c.Locked, c.HiddenDiffers)),
        .. preview.DroppedKeys.Select(d =>
            new ChangeRow("secrets." + d.Name, Loc.Instance["Sync_KeyStored"], Loc.Instance.Format("Sync_KeyDeleted", d.Target), false)),
    ];

    /// <summary>
    /// Überschrift (Zahl der Änderungen bzw. „nicht übernehmbar“), dann jede Meldung mit Aufzählungszeichen. Text aus der Datei
    /// bringt keine eigenen Zeilen mit (WL-VORSCHAU): Umbrüche fallen weg, und wo eine lange Meldung am Rand umbricht, fehlt das
    /// Aufzählungszeichen. Es gehört nur der App.
    /// </summary>
    private static string Text(ImportPreview preview)
    {
        var title = preview.Errors.Count > 0 ? Loc.Instance["Sync_Invalid"]
            : Loc.Instance.Format("Sync_Preview", preview.Changes.Count(c => !c.Locked));
        var lines = new List<string>(preview.Errors);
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
        lines.AddRange(preview.KeptAddresses.Select(SyncCommands.KeptAddressText));
        return string.Join("\n", [title, .. lines.Select(l => "• " + VisibleText.OneLine(l).Replace('•', '·'))]);
    }

    /// <summary>
    /// Schreibt genau das, was die Vorschau gezeigt hat. Ergibt der Import inzwischen etwas anderes (Modus aktiviert, Key
    /// gespeichert, Einstellung oder Richtlinie geändert), zeigt der erste Klick die neue Vorschau und schreibt nichts
    /// (<see cref="PreviewChanged"/>).
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanApply))]
    public async Task Apply()
    {
        if (_json is not { } json || (PreviewChanged && Time.GetElapsedTime(_changedAt) < ReadTime))
        {
            return;
        }
        CanApply = false;
        PreviewChanged = false;
        _json = null;
        try
        {
            var preview = await ComputeAsync(json);
            var (rows, text) = (Rows(preview), Text(preview));
            if (preview.Settings is not { } settings || text != _shownText || !rows.SequenceEqual(Changes))
            {
                Show(json, preview, rows, text);
                _changedAt = Time.GetTimestamp();
                PreviewChanged = true;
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
