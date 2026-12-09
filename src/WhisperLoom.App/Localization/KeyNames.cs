using WhisperLoom.App.Platform.Windows.Input;

namespace WhisperLoom.App.Localization;

/// <summary>
/// Tastenkappen in der Sprache der Oberfläche (R-22, EXTRA-DETAILS): gespeichert bleibt die Kombination englisch
/// ("Ctrl+Alt+Space"), angezeigt wird sie deutsch „Strg+Alt+Leertaste“ bzw. englisch „Ctrl+Alt+Space“. Die einzige Stelle, an
/// der Tastennamen für die Anzeige entstehen; Hilfetexte nutzen dieselben Namen (Strg, Umschalt, Leertaste, Win, Entf).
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
        _ => part,
    };
}
