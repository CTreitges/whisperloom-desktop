using System.Globalization;

namespace WhisperLoom.App.ViewModels.Settings;

/// <summary>
/// Seite „System“ › Oberfläche, Teil „Bühne“ (WD-MENU, R-6): Schriftgröße und „Dunkel für Beamer“, vorher unter „Diktat“.
/// Nur verschoben – Grenzen und Speichern wie vorher.
/// </summary>
public sealed partial class SystemPageViewModel
{
    public const int MinFontSize = 16;
    public const int MaxFontSize = 96;

    /// <summary>Schriftgröße der Bühne als Text; gültig 16–96 (wie Strg+Plus/Minus in der Bühne).</summary>
    public string StageFontSize
    {
        get => Session.Desktop.StageFontSize.ToString(CultureInfo.InvariantCulture);
        set => SetNumber("desktop.stageFontSize", value, MinFontSize, MaxFontSize, zeroAllowed: false, v => Session.Desktop.StageFontSize = v);
    }

    /// <summary>„Dunkel für Beamer“ (Entscheidung 19): Bühne dunkel, auch wenn das System hell ist; in der Bühne Strg+D.</summary>
    public bool StageDark
    {
        get => Session.Desktop.StageDark;
        set
        {
            if (value == Session.Desktop.StageDark)
            {
                return;
            }
            Session.Desktop.StageDark = value;
            OnPropertyChanged();
            Session.Touch();
        }
    }
}
