using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Views.Help;

/// <summary>Zeile der Karte „Kurz erklärt“: was die Taste tut und die eingestellte Kombination (leer = aus).</summary>
public sealed record HelpShortcutView(string LabelKey, string Keys)
{
    public string Label => Loc.Instance[LabelKey];

    public bool IsOff => string.IsNullOrWhiteSpace(Keys);

    public string KeysText => IsOff ? Loc.Instance["Help_Short_Off"] : KeyNames.Display(Keys);
}

/// <summary>
/// Die vier wichtigsten Tastenkürzel mit ihren eingestellten Werten für die Karte „Kurz erklärt“ der Hilfe-Übersicht
/// (WD-HELP, R-9): Halten, Umschalten, Nächster Modus, Markierung verarbeiten. Ohne Einstellungen (Tests) die Standards.
/// </summary>
public sealed record HelpShortcuts(string Hold, string Toggle, string Next, string Selection)
{
    public static readonly HelpShortcuts Defaults = From(new WhisperLoomSettings());

    /// <summary>
    /// Linux (EXTRA-UI-SMALL, U1): keine globalen Tastenkürzel, sondern ein Kürzel der Desktop-Umgebung auf einen Befehl
    /// (Einstellungen › Diktat, docs/linux-shortcuts.md). Die Karte nennt die Befehle; „Halten“ gibt es dort nicht.
    /// </summary>
    public static readonly HelpShortcuts Linux =
        new("", "WhisperLoom toggle", "WhisperLoom stage next", "WhisperLoom process-selection") { IsLinux = true };

    /// <summary>Karte für die Plattform: Windows die eingestellten Kürzel (ohne Einstellungen die Standards), Linux die Befehle.</summary>
    public static HelpShortcuts For(WhisperLoomSettings? settings, bool windows) =>
        !windows ? Linux : settings is null ? Defaults : From(settings);

    /// <summary>Linux-Karte: Befehle statt Tasten, eigener Satz unter der Karte.</summary>
    public bool IsLinux { get; init; }

    /// <summary>Schlüssel des Satzes unter der Karte.</summary>
    public string WhereKey => IsLinux ? "Extra_Short_WhereLinux" : "Help_Short_Where";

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
        .. IsLinux ? Array.Empty<HelpShortcutView>() : [new("Help_Short_Hold", Hold)],
        new("Help_Short_Toggle", Toggle),
        new("Help_Short_Next", Next),
        new("Help_Short_Selection", Selection),
    ];
}
