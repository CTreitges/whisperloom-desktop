using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace WhisperLoom.App.Design;

/// <summary>
/// Liste hinter „Eigene“ (WD-MODES-UI, Vertrag „Bedienung“): Rechtsklick bzw. Kontextmenü-Taste auf „Eigene“ öffnet alle eigenen
/// Modi mit „Bearbeiten …“. Lange Listen rollen und filtern beim Tippen (R-17); keine Obergrenze.
/// </summary>
public sealed partial class StagePickerViewModel
{
    private List<StageOption> _customs = [];

    /// <summary>Eigene Modi, gefiltert nach <see cref="OwnFilter"/>.</summary>
    public ObservableCollection<StageOption> OwnModes { get; } = [];

    /// <summary>Alle eigenen Modi (ungefiltert).</summary>
    public IReadOnlyList<StageOption> Customs => _customs;

    /// <summary>„Bearbeiten …“: öffnet Einstellungen › Modi (der Aufrufer entscheidet, wie).</summary>
    public event Action? EditRequested;

    [ObservableProperty]
    private bool _isOwnListOpen;

    [ObservableProperty]
    private string _ownFilter = "";

    /// <summary>Hinweis unter der Liste (gesperrter Modus); null = keiner.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHint))]
    private string? _hint;

    public bool HasHint => Hint is not null;

    /// <summary>
    /// X-2 (WD-FIXES): gesetzt, solange ein App-Profil mit eigener Stufe gilt. Eigene Modi (Platz oder „Eigene“) wirken
    /// dann nicht; statt eines wirkungslosen Tipps zeigt der Wähler diesen Hinweis. null = eigene Modi wählbar.
    /// </summary>
    public string? CustomBlockedHint { get; set; }

    /// <summary>true, wenn <paramref name="key"/> ein eigener Modus ist und gerade nicht wirken kann (Hinweis gesetzt).</summary>
    private bool BlockedCustom(string key)
    {
        if (CustomBlockedHint is null || !Services.ModeSlots.IsCustom(key))
        {
            return false;
        }
        Hint = CustomBlockedHint;
        return true;
    }

    /// <summary>Wirksamer eigener Modus (<c>custom:&lt;id&gt;</c>) für das Häkchen in der Liste.</summary>
    private string? _activeCustom;

    partial void OnOwnFilterChanged(string value) => Filter();

    private void SetCustoms(IEnumerable<Services.ModeEntry> customs)
    {
        _customs = [.. customs.Select(c => new StageOption(c.Key, c.Label, -1, c.Locked))];
        Filter();
    }

    /// <summary>Häkchen in der Liste: der wirksame eigene Modus.</summary>
    public void MarkCustom(string? activeKey)
    {
        _activeCustom = activeKey;
        foreach (var option in _customs)
        {
            option.IsCurrent = option.Key == activeKey;
        }
    }

    private void Filter()
    {
        var filter = OwnFilter.Trim();
        OwnModes.Clear();
        foreach (var option in _customs.Where(o => filter.Length == 0 || o.Label.Contains(filter, StringComparison.CurrentCultureIgnoreCase)))
        {
            OwnModes.Add(option);
        }
        MarkCustom(_activeCustom);
    }

    /// <summary>Rechtsklick auf „Eigene“: Liste öffnen (nur mit eigenen Modi).</summary>
    [RelayCommand]
    public void OpenOwnList()
    {
        if (_customs.Count == 0)
        {
            return;
        }
        OwnFilter = "";
        IsOwnListOpen = true;
    }

    /// <summary>Klick auf einen eigenen Modus in der Liste: wählt genau ihn.</summary>
    [RelayCommand]
    public void PickOwn(StageOption? option)
    {
        if (option is null)
        {
            return;
        }
        if (option.Locked)
        {
            Hint = Localization.Loc.Instance["Nav_ModesLockedHint"];
            return;
        }
        if (BlockedCustom(option.Key))
        {
            return;
        }
        Hint = null;
        IsOwnListOpen = false;
        Current = Services.ModeSlots.OwnKey;
        Chosen?.Invoke(option.Key);
    }

    [RelayCommand]
    public void EditOwn()
    {
        IsOwnListOpen = false;
        EditRequested?.Invoke();
    }
}
