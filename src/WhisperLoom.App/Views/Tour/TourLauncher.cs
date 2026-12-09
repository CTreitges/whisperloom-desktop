namespace WhisperLoom.App.Views.Tour;

/// <summary>
/// Einstieg in die Tour von überall (Seitenleiste der Einstellungen, Hilfe-Übersicht, Abschlussseite der Einrichtung, System ›
/// Einführung): Die App setzt <see cref="Handler"/> auf <see cref="TourHost.Open"/>; null = Knopf ohne Wirkung (Tests ohne App).
/// </summary>
public static class TourLauncher
{
    public static Action? Handler { get; set; }

    public static void Open() => Handler?.Invoke();
}

/// <summary>Knopf, der die Tour öffnet; Aussehen und Inhalt wie jeder Knopf (Klassen und Inhalt an der Fundstelle).</summary>
public sealed class TourButton : Avalonia.Controls.Button
{
    protected override Type StyleKeyOverride => typeof(Avalonia.Controls.Button);

    protected override void OnClick()
    {
        base.OnClick();
        TourLauncher.Open();
    }
}
