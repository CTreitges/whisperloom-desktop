using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Views.Help;

/// <summary>Zeile der Karte „Kurz erklärt“: was die Taste tut und die eingestellte Kombination (leer = aus).</summary>
public sealed record HelpShortcutView(string LabelKey, string Keys)
{
    public string Label => Loc.Instance[LabelKey];

    public bool IsOff => Keys.Length == 0;

    public string KeysText => IsOff ? Loc.Instance["Help_Short_Off"] : KeyNames.Display(Keys);
}

/// <summary>
/// Die vier wichtigsten Tastenkürzel mit ihren eingestellten Werten für die Karte „Kurz erklärt“ der Hilfe-Übersicht
/// (WD-HELP, R-9): Halten, Umschalten, Nächster Modus, Markierung verarbeiten. Ohne Einstellungen (Tests) die Standards.
/// </summary>
public sealed record HelpShortcuts(string Hold, string Toggle, string Next, string Selection)
{
    public static readonly HelpShortcuts Defaults = From(new WhisperLoomSettings());

    /// <summary>Aus den Einstellungen; „Globale Tastenkürzel“ aus → alle aus, Markierung ohne Kürzel → aus.</summary>
    public static HelpShortcuts From(WhisperLoomSettings settings)
    {
        var desktop = SettingsStore.Desktop(settings);
        if (!desktop.HotkeysEnabled)
        {
            return new("", "", "", "");
        }
        return new(desktop.HotkeyHold, desktop.HotkeyToggle, desktop.HotkeyStage, settings.Selection.HotkeyCombo);
    }

    public IReadOnlyList<HelpShortcutView> Rows =>
    [
        new("Help_Short_Hold", Hold),
        new("Help_Short_Toggle", Toggle),
        new("Help_Short_Next", Next),
        new("Help_Short_Selection", Selection),
    ];
}
