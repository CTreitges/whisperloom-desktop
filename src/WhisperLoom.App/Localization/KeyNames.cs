using WhisperLoom.App.Platform.Windows.Input;

namespace WhisperLoom.App.Localization;

/// <summary>
/// Tastenkappen in der Sprache der Oberfläche (R-22, EXTRA-DETAILS): gespeichert bleibt die Kombination englisch
/// ("Ctrl+Alt+Space"), angezeigt wird sie deutsch „Strg+Alt+Leertaste“ bzw. englisch „Ctrl+Alt+Space“. Die einzige Stelle, an
/// der Tastennamen für die Anzeige entstehen; Hilfetexte nutzen dieselben Namen (Strg, Umschalt, Leertaste, Win, Entf).
/// Enter, Rücktaste und Esc kommen aus den Texten des Overlays (<c>Keycap_*</c>), alle anderen aus <c>Extra_Key_*</c>.
/// </summary>
public static class KeyNames
{
    /// <summary>Kombination für die Anzeige; leer bleibt leer, Unlesbares bleibt wie gespeichert.</summary>
    public static string Display(string? combo)
    {
        if (string.IsNullOrWhiteSpace(combo))
        {
            return "";
        }
        var normalized = Hotkey.Parse(combo)?.ToString() ?? combo;
        return string.Join("+", normalized.Split('+').Select(Name));
    }

    private static string Name(string part) => part switch
    {
        "Ctrl" => Loc.Instance["Extra_Key_Ctrl"],
        "Shift" => Loc.Instance["Extra_Key_Shift"],
        "Space" => Loc.Instance["Extra_Key_Space"],
        "Win" => Loc.Instance["Extra_Key_Win"],
        "Delete" => Loc.Instance["Extra_Key_Delete"],
        "Enter" => Loc.Instance["Keycap_Enter"],
        "Backspace" => Loc.Instance["Keycap_Backspace"],
        "Esc" => Loc.Instance["Keycap_Esc"],
        "Insert" => Loc.Instance["Extra_Key_Insert"],
        "Home" => Loc.Instance["Extra_Key_Home"],
        "End" => Loc.Instance["Extra_Key_End"],
        "PageUp" => Loc.Instance["Extra_Key_PageUp"],
        "PageDown" => Loc.Instance["Extra_Key_PageDown"],
        "Left" => Loc.Instance["Extra_Key_Left"],
        "Up" => Loc.Instance["Extra_Key_Up"],
        "Right" => Loc.Instance["Extra_Key_Right"],
        "Down" => Loc.Instance["Extra_Key_Down"],
        "CapsLock" => Loc.Instance["Extra_Key_CapsLock"],
        "ScrollLock" => Loc.Instance["Extra_Key_ScrollLock"],
        "PrintScreen" => Loc.Instance["Extra_Key_PrintScreen"],
        "Apps" => Loc.Instance["Extra_Key_Apps"],
        _ => part, // Alt, Tab, Pause, Buchstaben, Ziffern und F-Tasten heißen in beiden Sprachen gleich
    };
}
