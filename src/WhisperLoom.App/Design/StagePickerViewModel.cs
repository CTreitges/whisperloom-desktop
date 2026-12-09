using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace WhisperLoom.App.Design;

/// <summary>Eine Zeile im Stufen-Wähler; gesperrt = sichtbar mit Hinweis, Wahl zeigt nur den Hinweis (WD-MODES-UI).</summary>
public sealed partial class StageOption(string key, string label, int number, bool locked = false) : ObservableObject
{
    public string Key { get; } = key;

    public string Label { get; } = label;

    public bool Locked { get; } = locked;

    /// <summary>Platz „Eigene“: Rechtsklick öffnet die Liste aller eigenen Modi.</summary>
    public bool IsOwn => Key == Services.ModeSlots.OwnKey;

    /// <summary>Sichtbarer Text: gesperrt mit Zusatz „– gesperrt“.</summary>
    public string Text => Locked ? Localization.Loc.Instance.Format("Modes_LockedEntry", Label) : Label;

    /// <summary>Ziffer 0–9; -1 = keine (ab der zehnten Zeile). „Aus“ trägt im Diktat-Wähler die 0 (R-15).</summary>
    public int Number { get; } = number;

    public string NumberText => Number is >= 0 and <= 9 ? Number.ToString(System.Globalization.CultureInfo.InvariantCulture) : "";

    /// <summary>Tastatur-Markierung (↑/↓, Tab).</summary>
    [ObservableProperty]
    private bool _isHighlighted;

    /// <summary>Die aktuell eingestellte Stufe (Häkchen).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    private bool _isCurrent;

    /// <summary>Name für Screenreader: das Häkchen sieht man nur, darum „Glätten, aktuelle Stufe“ (markierung.html Befund 6).</summary>
    public string AccessibleName => IsCurrent ? Localization.Loc.Instance.Format("Stage_OptionCurrent", Text) : Text;
}

/// <summary>
/// Stufen-Wähler (W2-OUT, wiederverwendbar für Verlauf, Overlay und W2-SEL am Cursor): Liste der Stufen, aktuelle Stufe mit
/// Häkchen, Auswahl per Klick, ↑/↓ bzw. Tab/Umschalt+Tab (rundum), Ziffer 1–9 (wählt sofort), Enter (wählt die markierte),
/// Esc (bricht ab). Wählen löst <see cref="Chosen"/> aus, Abbrechen <see cref="Cancelled"/>; was dann passiert, entscheidet
/// der Aufrufer.
/// </summary>
public sealed partial class StagePickerViewModel : ObservableObject
{
    /// <summary>Ziffer der ersten Zeile: 1, im Diktat-Wähler mit „Aus“ 0.</summary>
    private int _firstNumber = 1;

    public StagePickerViewModel(IEnumerable<(string Key, string Label)> stages, string? current = null)
        : this(stages.Select(s => new Services.ModeEntry(s.Key, s.Label)), current)
    {
    }

    /// <summary>
    /// Modus-Wähler (WD-MODES-UI): <paramref name="entries"/> aus <see cref="Services.ModeSlots"/>, <paramref name="customs"/>
    /// = alle eigenen Modi für die Liste hinter „Eigene“. <paramref name="zeroForOff"/>: „Aus“ trägt die Ziffer 0, die Plätze
    /// 1–4 wie im Markierungs-Wähler (R-15).
    /// </summary>
    public StagePickerViewModel(IEnumerable<Services.ModeEntry> entries, string? current, IEnumerable<Services.ModeEntry>? customs = null,
        bool zeroForOff = false)
    {
        _zeroForOff = zeroForOff;
        Update(entries, current, customs);
    }

    private readonly bool _zeroForOff;

    /// <summary>
    /// Zeilen neu (nach einer Wahl: „Eigene: &lt;Name&gt;“), Markierung bleibt auf derselben Position. <paramref name="active"/> =
    /// wirksamer Modus; das Häkchen trägt sein Platz, bei einem eigenen Modus ohne Platz „Eigene“, sonst keine Zeile (F2).
    /// </summary>
    public void Update(IEnumerable<Services.ModeEntry> entries, string? active, IEnumerable<Services.ModeEntry>? customs = null)
    {
        var list = entries.ToList();
        var highlighted = Highlighted;
        _firstNumber = _zeroForOff && list.Count > 0 && list[0].Key == "off" ? 0 : 1;
        Options.Clear();
        for (var i = 0; i < list.Count; i++)
        {
            var number = i + _firstNumber;
            Options.Add(new StageOption(list[i].Key, list[i].Label, number <= 9 ? number : -1, list[i].Locked));
        }
        SetCustoms(customs ?? []);
        MarkCustom(active);
        var current = active is null ? null : Services.ModeSlots.Marked(list, active);
        Current = current;
        OnCurrentChanged(current);
        Highlighted = -1;
        Highlight(highlighted >= 0 && highlighted < Options.Count ? highlighted : Math.Max(0, IndexOf(current)));
    }

    public ObservableCollection<StageOption> Options { get; } = [];

    /// <summary>Gewählte Stufe (Schlüssel).</summary>
    public event Action<string>? Chosen;

    public event Action? Cancelled;

    [ObservableProperty]
    private string? _current;

    [ObservableProperty]
    private int _highlighted = -1;

    public StageOption? HighlightedOption => Highlighted >= 0 && Highlighted < Options.Count ? Options[Highlighted] : null;

    partial void OnCurrentChanged(string? value)
    {
        foreach (var o in Options)
        {
            o.IsCurrent = o.Key == value;
        }
    }

    partial void OnHighlightedChanged(int value)
    {
        for (var i = 0; i < Options.Count; i++)
        {
            Options[i].IsHighlighted = i == value;
        }
        OnPropertyChanged(nameof(HighlightedOption));
    }

    /// <summary>Markierung um <paramref name="delta"/> verschieben, am Ende rundum.</summary>
    public void Move(int delta)
    {
        if (Options.Count > 0)
        {
            Highlight(((Highlighted + delta) % Options.Count + Options.Count) % Options.Count);
        }
    }

    public void Highlight(int index)
    {
        if (index >= 0 && index < Options.Count)
        {
            Highlighted = index;
        }
    }

    /// <summary>Ziffer 0–9: diese Zeile sofort wählen; false, wenn es sie nicht gibt.</summary>
    public bool ChooseNumber(int number)
    {
        var index = number - _firstNumber;
        if (number is < 0 or > 9 || index < 0 || index >= Options.Count)
        {
            return false;
        }
        Highlight(index);
        Confirm();
        return true;
    }

    /// <summary>Enter: die markierte Stufe wählen.</summary>
    [RelayCommand]
    public void Confirm()
    {
        if (HighlightedOption is not { } option)
        {
            return;
        }
        if (option.Locked)
        {
            // Wie „Prompt“: gesperrt heißt Hinweis statt Aufruf (Vertrag „Freischaltung“).
            Hint = Localization.Loc.Instance["Nav_ModesLockedHint"];
            return;
        }
        if (BlockedCustom(option.Key))
        {
            return;
        }
        Hint = null;
        Current = option.Key;
        Chosen?.Invoke(option.Key);
    }

    /// <summary>Klick auf eine Zeile.</summary>
    [RelayCommand]
    public void Pick(StageOption? option)
    {
        if (option is not null && Options.IndexOf(option) is var index and >= 0)
        {
            Highlight(index);
            Confirm();
        }
    }

    [RelayCommand]
    public void Cancel()
    {
        if (IsOwnListOpen)
        {
            IsOwnListOpen = false;
            return;
        }
        Cancelled?.Invoke();
    }

    private int IndexOf(string? key)
    {
        for (var i = 0; i < Options.Count; i++)
        {
            if (Options[i].Key == key)
            {
                return i;
            }
        }
        return -1;
    }
}
