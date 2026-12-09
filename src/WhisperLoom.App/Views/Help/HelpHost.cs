namespace WhisperLoom.App.Views.Help;

/// <summary>
/// Das eine Hilfe-Fenster der App (WD-HELP): <see cref="Open"/> erzeugt es beim ersten Aufruf, holt es danach nach vorn und
/// zeigt den Abschnitt. Die App hängt <see cref="Open"/> an <see cref="HelpLauncher.Handler"/>; die Tests der Hilfe-Knöpfe
/// nutzen denselben Weg und prüfen das echte Fenster.
/// </summary>
public sealed class HelpHost(Func<HelpViewModel> create)
{
    public HelpWindow? Window { get; private set; }

    /// <summary>
    /// X-6 (WD-FIXES): eingestellte Tastenkürzel für „Kurz erklärt“, bei jedem Öffnen und jedem Aktivieren frisch gelesen —
    /// sonst zeigte die offene Hilfe nach einer Änderung in den Einstellungen die alten. null = was die Hilfe beim Bau bekam.
    /// </summary>
    public Func<HelpShortcuts>? Shortcuts { get; init; }

    /// <summary>
    /// Die Hilfe der App: Kürzel aus den aktuellen Einstellungen (<paramref name="settings"/>; null = Standards); unter Linux die
    /// Befehle fürs Desktop-Kürzel (EXTRA-UI-SMALL, U1). <paramref name="windows"/>: null = dieses Betriebssystem.
    /// </summary>
    public static HelpHost ForSettings(Func<Core.Contracts.Settings.WhisperLoomSettings?> settings, bool? windows = null)
    {
        var onWindows = windows ?? OperatingSystem.IsWindows();
        return new(() => new HelpViewModel()) { Shortcuts = () => HelpShortcuts.For(settings(), onWindows) };
    }

    public void Open(string topic)
    {
        if (Window is null)
        {
            Window = new HelpWindow(create());
            Window.Closed += (_, _) => Window = null;
            Window.Activated += (_, _) => RefreshShortcuts();
        }
        RefreshShortcuts();
        Window.Show();
        Window.Activate();
        Window.ShowTopic(topic);
    }

    private void RefreshShortcuts()
    {
        if (Shortcuts is { } read && Window?.Help is { } help)
        {
            help.SetShortcuts(read());
        }
    }
}
