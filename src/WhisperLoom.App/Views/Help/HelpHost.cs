namespace WhisperLoom.App.Views.Help;

/// <summary>
/// Das eine Hilfe-Fenster der App (WD-HELP): <see cref="Open"/> erzeugt es beim ersten Aufruf, holt es danach nach vorn und
/// zeigt den Abschnitt. Die App hängt <see cref="Open"/> an <see cref="HelpLauncher.Handler"/>; die Tests der Hilfe-Knöpfe
/// nutzen denselben Weg und prüfen das echte Fenster.
/// </summary>
public sealed class HelpHost(Func<HelpViewModel> create)
{
    public HelpWindow? Window { get; private set; }

    public void Open(string topic)
    {
        if (Window is null)
        {
            Window = new HelpWindow(create());
            Window.Closed += (_, _) => Window = null;
        }
        Window.Show();
        Window.Activate();
        Window.ShowTopic(topic);
    }
}
