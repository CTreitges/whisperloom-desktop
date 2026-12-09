namespace WhisperLoom.App.Views.Tour;

/// <summary>Ganze Tour (Erststart, Tour-Knopf) oder das Angebot „Neu: Tour ansehen?“ nach einem Update.</summary>
public enum TourMode
{
    Full,
    Offer,
}

/// <summary>
/// Ein Schritt der Einstiegs-Tour (WD-TOUR): Bild aus <c>Assets/Help/screens.json</c> (Name <c>tour-…</c>), Hilfe-Abschnitt für
/// „Mehr dazu“ und die Tour-Version, mit der der Schritt dazukam. Texte: <c>Tour_&lt;Id&gt;_Title</c>, <c>Tour_&lt;Id&gt;_Text</c>
/// und je Markierung im Bild <c>Tour_&lt;Id&gt;_&lt;n&gt;</c>.
/// </summary>
/// <param name="Since">Tour-Version, mit der der Schritt neu ist; 0 = Grundlagen, die bestehende Nutzer kennen.</param>
/// <param name="WindowsOnly">Schritt über die globalen Tastenkürzel (gibt es unter Linux nicht).</param>
public sealed record TourStep(string Id, string Chapter, string HelpTopic, int Since, bool WindowsOnly = false)
{
    public string Shot => "tour-" + Id;

    public string TitleKey => $"Tour_{Id}_Title";

    public string TextKey => $"Tour_{Id}_Text";

    public string LegendKey(int number) => $"Tour_{Id}_{number}";
}

/// <summary>
/// Schritte der Tour in Reihenfolge (Storyboard des Reviews, T-1 bis T-10) in drei Kapiteln. <see cref="Version"/> steigt, wenn
/// Schritte dazukommen; wer eine ältere Version gesehen hat, bekommt einmal „Neu: Tour ansehen?“ mit den neuen Schritten.
/// </summary>
public static class TourCatalog
{
    /// <summary>Aktuelle Tour-Version; gespeichert als <c>desktop.tourSeenVersion</c>.</summary>
    public const int Version = 1;

    public static IReadOnlyList<TourStep> Steps { get; } =
    [
        new("tray", "dictate", "start", 0),
        new("hold", "dictate", "hotkeys", 0, WindowsOnly: true),
        new("toggle", "dictate", "dictation", 0, WindowsOnly: true),
        new("modes", "dictate", "modes", 0),
        new("instruct", "customize", "modes", 1),
        new("prompt", "customize", "modes", 1),
        new("slots", "customize", "modes", 1),
        new("custom", "customize", "modes", 1),
        new("selection", "customize", "selection", 0, WindowsOnly: true),
        new("help", "end", Help.HelpCatalog.Overview, 0),
    ];

    /// <summary>Schritte für <paramref name="mode"/>: alle, oder nach einem Update nur die seit <paramref name="seenVersion"/> neuen und der Abschluss.</summary>
    public static IReadOnlyList<TourStep> For(TourMode mode, int seenVersion, bool windows) =>
    [
        .. Steps.Where(s => windows || !s.WindowsOnly)
            .Where(s => mode == TourMode.Full || s.Since > seenVersion || s == Steps[^1]),
    ];
}
