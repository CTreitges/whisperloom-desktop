using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.ViewModels.Settings;

/// <summary>Eine Zeile der Liste eigener Modi: Name und erste Zeile der Anweisung.</summary>
public sealed record CustomModeRow(string Id, string Name, string FirstLine, bool IsActive);

/// <summary>
/// Eigene Modi auf der Seite „Modi“: anlegen, bearbeiten, löschen (mit „Rückgängig“), sortieren (Reihenfolge = Durchschalten),
/// aktiver eigener Modus. Unbekannte Felder eines Modus (<see cref="CustomMode.Extra"/>) bleiben beim Bearbeiten erhalten.
/// </summary>
public sealed partial class ModesPageViewModel
{
    private (CustomMode Mode, int Index, bool WasActive)? _deleted;

    public ObservableCollection<CustomModeRow> Modes { get; } = [];

    public bool IsEmpty => Modes.Count == 0;

    /// <summary>Auswahl „Aktiver eigener Modus“: „Keiner“ + alle eigenen Modi.</summary>
    public ObservableCollection<Choice> ActiveChoices { get; } = [];

    private Choice? _active;

    /// <summary>
    /// Hat die IT die Stufe festgelegt, gilt sie auch bei aktivem eigenem Modus. Eine Wahl hier wirkte dann nicht, gälte aber ohne
    /// Frage, sobald die Sperre fällt. Deshalb ist sie gesperrt.
    /// </summary>
    public bool CanChooseActive => !Session.LivePolicy.IsLocked("refine.stage");

    /// <summary>Warum die Auswahl gesperrt ist, samt dem Modus, der vor der Sperre aktiv war und danach wieder gilt.</summary>
    public string ActiveLockedText => CustomModeRules.Active(Refine) is { } later
        ? Loc.Instance["Modes_ActiveLocked"] + " " + Loc.Instance.Format("Modes_ActiveLockedLater", ModeSlots.NameOf(later))
        : Loc.Instance["Modes_ActiveLocked"];

    public Choice? Active
    {
        get => _active;
        set
        {
            if (value is null || !SetProperty(ref _active, value) || _rebuilding || value.Value == Refine.CustomActive)
            {
                return;
            }
            if (CanChooseActive)
            {
                Session.ChangeModes(r => r.CustomActive = value.Value);
            }
            Rebuild();
        }
    }

    protected override void OnLanguageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnLanguageChanged(sender, e);
        OnPropertyChanged(nameof(ActiveLockedText));
    }

    private bool _rebuilding;

    [ObservableProperty]
    private bool _isEditing;

    /// <summary>ID des bearbeiteten Modus; null = neuer Modus.</summary>
    [ObservableProperty]
    private string? _editingId;

    [ObservableProperty]
    private string _editName = "";

    [ObservableProperty]
    private string _editInstruction = "";

    [ObservableProperty]
    private string _editModel = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEditError))]
    private string? _editError;

    public bool HasEditError => EditError is not null;

    /// <summary>Meldung „„X“ gelöscht.“ mit Knopf „Rückgängig“; null = keine.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanUndo))]
    private string? _deletedText;

    public bool CanUndo => DeletedText is not null;

    private void RebuildCustom()
    {
        _rebuilding = true;
        var refine = Refine;
        var active = CanChooseActive ? refine.CustomActive : ""; // was wirklich gilt, wie auf der Bühne und im Tray
        Modes.Clear();
        foreach (var mode in refine.CustomModes)
        {
            Modes.Add(new CustomModeRow(mode.Id, ModeSlots.NameOf(mode), FirstLine(mode.Instruction), mode.Id == active));
        }
        ActiveChoices.Clear();
        ActiveChoices.Add(new Choice("", Loc.Instance["Modes_ActiveNone"]));
        foreach (var mode in refine.CustomModes)
        {
            ActiveChoices.Add(new Choice(mode.Id, ModeSlots.NameOf(mode)));
        }
        _active = ActiveChoices.FirstOrDefault(c => c.Value == active) ?? ActiveChoices[0];
        OnPropertyChanged(nameof(Active));
        OnPropertyChanged(nameof(ActiveLockedText));
        OnPropertyChanged(nameof(IsEmpty));
        _rebuilding = false;
    }

    private static string FirstLine(string text)
    {
        var line = text.Trim().Split('\n')[0].Trim();
        return line.Length > 80 ? line[..80] + " …" : line;
    }

    [RelayCommand]
    private void Add()
    {
        EditingId = null;
        EditName = "";
        EditInstruction = "";
        EditModel = "";
        EditError = null;
        IsEditing = true;
    }

    [RelayCommand]
    private void Edit(CustomModeRow? row)
    {
        if (row is null || CustomModeRules.Find(Refine, row.Id) is not { } mode)
        {
            return;
        }
        EditingId = mode.Id;
        EditName = mode.Name;
        EditInstruction = mode.Instruction;
        EditModel = mode.Model;
        EditError = null;
        IsEditing = true;
    }

    [RelayCommand]
    private void CancelEdit()
    {
        IsEditing = false;
        EditError = null;
    }

    /// <summary>Übernehmen: neuer Modus am Ende (ID aus dem Namen), bestehender an seiner Stelle (ID und Zusatzfelder bleiben).</summary>
    [RelayCommand]
    private void ApplyEdit()
    {
        var name = EditName.Trim();
        if (name.Length == 0)
        {
            EditError = Loc.Instance["Modes_NameMissing"];
            return;
        }
        var id = EditingId;
        Session.ChangeModes(r =>
        {
            if (id is not null && CustomModeRules.Find(r, id) is { } mode)
            {
                mode.Name = name;
                mode.Instruction = EditInstruction.Trim();
                mode.Model = EditModel.Trim();
            }
            else
            {
                r.CustomModes.Add(new CustomMode { Id = NewId(name, r.CustomModes), Name = name, Instruction = EditInstruction.Trim(), Model = EditModel.Trim() });
            }
        });
        IsEditing = false;
        EditError = null;
        Rebuild();
    }

    /// <summary>Löschen: war er aktiv, gilt danach wieder die Stufe. Plätze mit ihm fallen beim Lesen auf den Standard zurück.</summary>
    [RelayCommand]
    private void Delete(CustomModeRow? row)
    {
        if (row is null || CustomModeRules.Find(Refine, row.Id) is not { } mode)
        {
            return;
        }
        var index = Refine.CustomModes.IndexOf(mode);
        Session.AdoptLiveCustomActive(); // G1 (WD-FIXES): bei offenem Fenster über Tray/Overlay/Hotkey aktiviert
        var wasActive = Refine.CustomActive == mode.Id;
        Session.ChangeModes(r =>
        {
            r.CustomModes.RemoveAt(index);
            if (wasActive)
            {
                r.CustomActive = "";
            }
        });
        _deleted = (mode, index, wasActive);
        DeletedText = Loc.Instance.Format("Modes_Deleted", ModeSlots.NameOf(mode));
        Rebuild();
    }

    [RelayCommand]
    private void Undo()
    {
        if (_deleted is not { } deleted || CustomModeRules.Find(Refine, deleted.Mode.Id) is not null)
        {
            DeletedText = null;
            return;
        }
        // R2 (WD-FIXES Runde 2): Wurde inzwischen ein anderer Modus aktiv (Tray, Overlay, Hotkey), bleibt er aktiv.
        Session.AdoptLiveCustomActive();
        Session.ChangeModes(r =>
        {
            r.CustomModes.Insert(Math.Min(deleted.Index, r.CustomModes.Count), deleted.Mode);
            if (deleted.WasActive && r.CustomActive.Length == 0)
            {
                r.CustomActive = deleted.Mode.Id;
            }
        });
        _deleted = null;
        DeletedText = null;
        Rebuild();
    }

    [RelayCommand]
    private void MoveUp(CustomModeRow? row) => Move(row, -1);

    [RelayCommand]
    private void MoveDown(CustomModeRow? row) => Move(row, 1);

    private void Move(CustomModeRow? row, int delta)
    {
        var modes = Refine.CustomModes;
        var index = row is null ? -1 : modes.FindIndex(m => m.Id == row.Id);
        var target = index + delta;
        if (index < 0 || target < 0 || target >= modes.Count)
        {
            return;
        }
        Session.ChangeModes(r => (r.CustomModes[index], r.CustomModes[target]) = (r.CustomModes[target], r.CustomModes[index]));
        Rebuild();
    }

    /// <summary>ID aus dem Namen (a–z, 0–9, „-“, höchstens 32, eindeutig; Umlaute ausgeschrieben), sonst „modus“.</summary>
    public static string NewId(string name, IReadOnlyCollection<CustomMode> existing)
    {
        var text = name.ToLowerInvariant().Replace("ä", "ae").Replace("ö", "oe").Replace("ü", "ue").Replace("ß", "ss");
        var plain = new StringBuilder();
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }
            plain.Append(c is >= 'a' and <= 'z' or >= '0' and <= '9' ? c : '-');
        }
        var slug = string.Join('-', plain.ToString().Split('-', StringSplitOptions.RemoveEmptyEntries));
        slug = slug.Length == 0 ? "modus" : slug[..Math.Min(slug.Length, 28)].TrimEnd('-');
        var id = slug;
        for (var n = 2; existing.Any(m => m.Id == id); n++)
        {
            id = $"{slug}-{n}";
        }
        return id;
    }
}
