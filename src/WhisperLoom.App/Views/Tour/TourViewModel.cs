using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Views.Help;

namespace WhisperLoom.App.Views.Tour;

/// <summary>Eintrag der Schrittliste: Nummer, Titel und die Überschrift des Kapitels über dessen erstem Schritt.</summary>
public sealed class TourStepItem(TourStep step, int number, bool startsChapter) : ObservableObject
{
    public TourStep Step { get; } = step;

    public string NumberText { get; } = number.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public string Title => Loc.Instance[Step.TitleKey];

    public string? ChapterTitle => startsChapter ? Loc.Instance["Tour_Chapter_" + Step.Chapter] : null;

    internal void Refresh() => OnPropertyChanged(string.Empty);
}

/// <summary>
/// Einstiegs-Tour (WD-TOUR): Schritte mit Bild, Text und Legende der Markierungen; im Modus <see cref="TourMode.Offer"/> erst
/// die Frage „Neu: Tour ansehen?“, nach „Tour ansehen“ nur die neuen Schritte. Tastenkürzel in den Texten sind die eingestellten.
/// </summary>
public sealed partial class TourViewModel : ObservableObject, IDisposable
{
    private readonly HelpShortcuts _keys;
    private readonly bool _windows;
    private readonly IReadOnlyDictionary<string, HelpShot> _shots;

    public TourViewModel(TourMode mode = TourMode.Full, int seenVersion = 0, HelpShortcuts? shortcuts = null, bool? windows = null)
    {
        _keys = shortcuts ?? HelpShortcuts.Defaults;
        _windows = windows ?? OperatingSystem.IsWindows();
        _shots = HelpShots.LoadTour().ToDictionary(s => s.Name);
        _isOffer = mode == TourMode.Offer;
        var steps = TourCatalog.For(mode, seenVersion, _windows);
        StepItems = [.. steps.Select((s, i) => new TourStepItem(s, i + 1, i == 0 || steps[i - 1].Chapter != s.Chapter))];
        Loc.Instance.PropertyChanged += OnLanguageChanged;
    }

    /// <summary>Fenster schließen (Überspringen, Fertig, Esc).</summary>
    public event Action? CloseRequested;

    public IReadOnlyList<TourStepItem> StepItems { get; }

    /// <summary>Die Frage „Neu: Tour ansehen?“ steht da, die Schritte noch nicht.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSteps))]
    private bool _isOffer;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Current), nameof(Progress), nameof(Title), nameof(Text), nameof(Shot), nameof(Legend), nameof(CanBack), nameof(IsLast),
        nameof(ShowNext))]
    private int _index;

    public bool ShowSteps => !IsOffer;

    public TourStep Current => StepItems[Index].Step;

    public string Progress => Loc.Instance.Format("Tour_Progress", Index + 1, StepItems.Count);

    public string Title => Loc.Instance[Current.TitleKey];

    /// <summary>Text des Schritts mit den eingestellten Tastenkürzeln ({0} Halten, {1} Umschalten, {2} Nächster Modus, {3} Markierung).</summary>
    public string Text
    {
        get
        {
            // Ohne globale Tastenkürzel (Linux) gibt es für manche Schritte einen eigenen Satz ohne Taste.
            var plain = Current.TextKey + "_NoKeys";
            var key = !_windows && !Loc.Instance[plain].StartsWith('!') ? plain : Current.TextKey;
            return Loc.Instance.Format(key, Key(_keys.Hold), Key(_keys.Toggle), Key(_keys.Next), Key(_keys.Selection));
        }
    }

    /// <summary>Name des Bilds in <c>screens.json</c>.</summary>
    public string Shot => Current.Shot;

    /// <summary>Je Markierung im Bild (Ziffer) ein Satz.</summary>
    public IReadOnlyList<HelpLegend> Legend =>
        [.. _shots[Current.Shot].Markers.Select((_, i) => new HelpLegend(i + 1, Loc.Instance[Current.LegendKey(i + 1)]))];

    public string OfferText => Loc.Instance.Format("Tour_Offer_Text", StepItems.Count);

    public bool CanBack => Index > 0;

    public bool IsLast => Index == StepItems.Count - 1;

    public bool ShowNext => !IsLast;

    /// <summary>Tastenkappe in der Sprache der Oberfläche, wie im Bild daneben (<see cref="KeyNames"/>).</summary>
    private static string Key(string combo) => KeyNames.Display(combo) is { Length: > 0 } keys ? keys : Loc.Instance["Tour_KeyOff"];

    /// <summary>„Tour ansehen“ im Angebot: die Schritte zeigen.</summary>
    [RelayCommand]
    public void Start() => IsOffer = false;

    [RelayCommand]
    public void Next()
    {
        if (IsLast)
        {
            Close();
        }
        else
        {
            Index++;
        }
    }

    [RelayCommand]
    public void Back()
    {
        if (CanBack)
        {
            Index--;
        }
    }

    /// <summary>Überspringen, „Fertig“ bzw. Esc.</summary>
    [RelayCommand]
    public void Close() => CloseRequested?.Invoke();

    /// <summary>„Mehr dazu in der Hilfe“: der Abschnitt zum Schritt.</summary>
    [RelayCommand]
    public void More() => HelpLauncher.Open(Current.HelpTopic);

    // Die Liste meldet beim Neuaufbau kurz „nichts gewählt“ (-1): der Schritt bleibt.
    partial void OnIndexChanged(int oldValue, int newValue)
    {
        if (newValue < 0 || newValue >= StepItems.Count)
        {
            Index = oldValue;
        }
    }

    private void OnLanguageChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(Loc.Language))
        {
            return;
        }
        foreach (var item in StepItems)
        {
            item.Refresh();
        }
        OnPropertyChanged(string.Empty);
    }

    public void Dispose() => Loc.Instance.PropertyChanged -= OnLanguageChanged;
}
