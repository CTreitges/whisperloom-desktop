using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Services;

/// <summary>
/// Neuladen aus den Dateien: Ein zweiter Prozess (<c>provision</c>, <c>import</c>, <c>join</c>) hat Einstellungen bzw.
/// Richtlinie geschrieben und der laufenden App <c>reload</c> gemeldet (aus DictationController.cs ausgelagert, Repo-Regel
/// ≤ 400 Zeilen).
/// </summary>
public sealed partial class DictationController
{
    /// <summary>
    /// Einstellungen und Richtlinie kamen neu aus den Dateien. Ein offenes Einstellungsfenster baut seine Arbeitskopie danach
    /// neu auf.
    /// </summary>
    public event Action? SettingsReloaded;

    /// <summary>
    /// Wie <see cref="ApplySettingsAsync"/>, für einen Stand aus den Dateien; meldet danach <see cref="SettingsReloaded"/> –
    /// auch wenn das Leeren des Verlaufs scheitert, denn der neue Stand gilt dann schon.
    /// </summary>
    public async Task ReloadSettingsAsync(WhisperLoomSettings settings)
    {
        try
        {
            await ApplySettingsAsync(settings);
        }
        finally
        {
            if (ReferenceEquals(Settings, settings))
            {
                SettingsReloaded?.Invoke();
            }
        }
    }
}
