using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;

namespace WhisperLoom.App.Tray;

/// <summary>
/// Untermenü „Modus“ im Tray (WD-MODES-UI, Zielstruktur „Tray-Menü neu“): „Aus“ + 4 Plätze, „Eigene: &lt;aktiver&gt;“ mit
/// höchstens <see cref="ModeSlots.TrayCustomLimit"/> eigenen Modi und „Alle Modi …“ (R-17), danach „Modi bearbeiten …“.
/// Gesperrte Modi stehen mit „– gesperrt“ da und öffnen die Seite „Modi“ statt eines Fehlaufrufs. Ein aktiver Modus ohne
/// Platz bekommt keine eigene Zeile (Nachtrag V1, F2): der Kopf „Modus: …“ nennt ihn.
/// </summary>
internal static class TrayModes
{
    /// <summary>Ziel von „Modi bearbeiten …“ und „Alle Modi …“ (Einstellungen, Seite „Modi“).</summary>
    public const string OpenTarget = "settings:modes";

    public static void Fill(NativeMenu menu, DictationController controller, Action<string> open)
    {
        var loc = Loc.Instance;
        var refine = controller.Settings.Refine;
        var entries = ModeSlots.Dictation(refine);
        var marked = ModeSlots.Marked(entries, controller.ActiveModeKey);
        menu.Items.Clear();
        foreach (var entry in entries)
        {
            menu.Items.Add(entry.Key == ModeSlots.OwnKey ? Own(entry, controller, open, marked == entry.Key) : Item(entry, controller, open, marked == entry.Key));
        }
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(new NativeMenuItem { Header = loc["Modes_TrayEdit"], Command = new RelayCommand(() => open(OpenTarget)) });
    }

    private static NativeMenuItem Item(ModeEntry entry, DictationController controller, Action<string> open, bool isChecked)
    {
        if (entry.Locked)
        {
            return new NativeMenuItem
            {
                Header = Loc.Instance.Format("Modes_LockedEntry", entry.Label),
                Command = new RelayCommand(() => open(OpenTarget)),
            };
        }
        var key = entry.Key;
        return new NativeMenuItem
        {
            Header = entry.Label,
            ToggleType = MenuItemToggleType.Radio,
            IsChecked = isChecked,
            Command = new RelayCommand(() => Select(controller, key)),
        };
    }

    /// <summary>„Eigene: &lt;aktiver&gt;“ mit Untermenü der eigenen Modi (höchstens neun, dann „Alle Modi …“).</summary>
    private static NativeMenuItem Own(ModeEntry entry, DictationController controller, Action<string> open, bool isChecked)
    {
        if (entry.Locked)
        {
            return Item(entry, controller, open, false);
        }
        var loc = Loc.Instance;
        var refine = controller.Settings.Refine;
        var sub = new NativeMenu();
        var customs = ModeSlots.Customs(refine);
        foreach (var custom in customs.Take(ModeSlots.TrayCustomLimit))
        {
            var key = custom.Key;
            sub.Items.Add(new NativeMenuItem
            {
                Header = custom.Label,
                ToggleType = MenuItemToggleType.Radio,
                IsChecked = controller.ActiveModeKey == key,
                Command = new RelayCommand(() => Select(controller, key)),
            });
        }
        if (customs.Count > ModeSlots.TrayCustomLimit)
        {
            sub.Items.Add(new NativeMenuItemSeparator());
            sub.Items.Add(new NativeMenuItem { Header = loc["Modes_TrayAll"], Command = new RelayCommand(() => open(OpenTarget)) });
        }
        return new NativeMenuItem { Header = entry.Label, ToggleType = MenuItemToggleType.Radio, IsChecked = isChecked, Menu = sub };
    }

    /// <summary>Wahl über <see cref="DictationController.SelectMode"/>; nicht (mehr) wählbar → nichts (das Menü baut sich neu).</summary>
    private static void Select(DictationController controller, string key)
    {
        try
        {
            controller.SelectMode(key);
        }
        catch (ArgumentException)
        {
            // Zwischen Aufbau und Klick geändert (z. B. Modus gelöscht): nichts tun.
        }
    }
}
