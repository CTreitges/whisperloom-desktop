namespace WhisperLoom.App.ViewModels.Settings;

/// <summary>
/// Seite „Diktat“ (UX-2): alles, was ein Diktat auslöst – Tastenkürzel (an/aus und je Aktion eine Zeile), Mikrofon und
/// Markierten Text verarbeiten (Entscheidung 8: bleibt hier). Die Bühne steht seit WD-MENU (R-6) unter System › Oberfläche.
/// Linux: Befehle für ein Kürzel der Desktop-Umgebung statt globaler Tastenkürzel.
/// </summary>
public sealed class DictationPageViewModel(SettingsViewModel session, string toggleCommand) : SettingsPageViewModel("dictation", "Dictation", session)
{
    public HotkeysViewModel Hotkeys => Session.Hotkeys;

    public bool IsLinux => !Hotkeys.Available;

    /// <summary>
    /// Sprachwechsel bei offenem Fenster: Tastenkappen und Konfliktwarnungen neu (R-22, EXTRA-DETAILS Nacharbeit 1; Prüfer-Fund:
    /// nach de → en stand „Strg+Win“ auf der Seite „Dictation“). Die Seite hört auf <c>Loc</c> und meldet sich beim Schließen
    /// ab; die Einrichtung tut dasselbe in <c>SetupViewModel.RaiseTexts</c>.
    /// </summary>
    protected override void OnLanguageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        base.OnLanguageChanged(sender, e);
        Hotkeys.RefreshTexts();
    }

    /// <summary>Befehl für ein Kürzel der Desktop-Umgebung (Linux).</summary>
    public string ToggleCommand { get; } = toggleCommand;

    /// <summary>Befehl „Markierung verarbeiten“ für ein Kürzel der Desktop-Umgebung (Linux, W2-SEL).</summary>
    public string SelectionCommand => ToggleCommand.EndsWith(" toggle", StringComparison.Ordinal)
        ? ToggleCommand[..^" toggle".Length] + " process-selection"
        : "WhisperLoom process-selection";
}
