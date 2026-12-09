using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.Tray;
using WhisperLoom.App.ViewModels.Settings;

namespace WhisperLoom.App.Tests.MenuStructure;

/// <summary>
/// WD-MENU: Tray-Menü-Modell in der neuen Ordnung (WD-REVIEW „Tray-Menü neu“, R-3, Nachtrag V1 F3) und der eine Knopf
/// „Server oder Anbieter hinzufügen …“ auf „Verbindungen“ (R-7).
/// </summary>
public sealed class MenuStructureTrayTest
{
    public MenuStructureTrayTest() => Loc.Instance.SetLanguage("de");

    private static List<string> Top(TrayMenu tray) =>
        [.. tray.Menu.Items.Select(i => i is NativeMenuItemSeparator ? "──" : ((NativeMenuItem)i).Header ?? "")];

    /// <summary>Menümodell als Bild: Einrückung = Untermenü, Linie = Trenner.</summary>
    private static void TrayShot(TrayMenu tray)
    {
        var lines = new StackPanel { Margin = new Avalonia.Thickness(16), Spacing = 2 };
        void Add(NativeMenuItemBase item, int depth)
        {
            var text = item switch
            {
                NativeMenuItemSeparator => "──────────",
                NativeMenuItem { ToggleType: MenuItemToggleType.Radio } radio => (radio.IsChecked ? "◉ " : "○ ") + radio.Header,
                NativeMenuItem plain => "   " + plain.Header + (plain.Menu is not null ? "  ▸" : ""),
                _ => "",
            };
            lines.Children.Add(new TextBlock { Text = text, Margin = new Avalonia.Thickness(depth * 28, 0, 0, 0), FontSize = 15,
                Foreground = Avalonia.Media.Brushes.Black });
            if (item is NativeMenuItem { Menu: { } sub } && depth == 0 && sub.Items.Count < 12)
            {
                foreach (var child in sub.Items)
                {
                    Add(child, depth + 1);
                }
            }
        }
        foreach (var item in tray.Menu.Items)
        {
            Add(item, 0);
        }
        var window = new Window { Width = 460, Height = 640, Content = new Border { Background = Avalonia.Media.Brushes.White, Child = lines } };
        window.Show();
        MenuStructureKit.Shot(window, "tray-menue");
        window.Close();
    }

    [AvaloniaFact]
    public void Tray_menu_follows_the_new_order_with_mode_head_and_help_and_tour()
    {
        using var f = new ControllerFixture(ModesUiKit.Settings(customs: 1));
        var opened = new List<string>();
        var tray = new TrayMenu(f.Controller, opened.Add, onSelection: () => Task.CompletedTask);
        Assert.Equal(["Aufnahme starten", "──", "Modus: Aus", "Markierung verarbeiten …", "Letzte Diktate", "──", "Bühne", "Verlauf", "──",
            "Einstellungen …", "Hilfe und Tour", "──", "WhisperLoom beenden"], Top(tray));
        Assert.StartsWith("WhisperLoom · Modus: ", tray.ToolTip, StringComparison.Ordinal);

        // Jeder Eintrag der zweiten und dritten Gruppe tut, was er sagt.
        foreach (var (header, target) in new[] { ("Bühne", "stage"), ("Verlauf", "history"), ("Einstellungen …", "settings"), ("Hilfe und Tour", "help") })
        {
            tray.Menu.Items.OfType<NativeMenuItem>().Single(i => i.Header == header).Command!.Execute(null);
            Assert.Equal(target, opened[^1]);
        }
        // „Modi bearbeiten …“ im Untermenü „Modus“ öffnet die Seite „Modi“, die jetzt auch die Freischaltung trägt.
        var mode = tray.Menu.Items.OfType<NativeMenuItem>().Single(i => i.Header == "Modus: Aus");
        mode.Menu!.Items.OfType<NativeMenuItem>().Single(i => i.Header == "Modi bearbeiten …").Command!.Execute(null);
        Assert.Equal(TrayModes.OpenTarget, opened[^1]);
        Assert.Equal("modes", SettingsCatalog.Find("refine.promptEnabled")!.Page);
        TrayShot(tray);

        Loc.Instance.SetLanguage("en");
        tray.Refresh();
        Assert.Equal("Mode: Off", mode.Header);
        Assert.Equal("Help and tour", tray.Menu.Items.OfType<NativeMenuItem>().Single(i => i.Header == "Help and tour").Header);
        Loc.Instance.SetLanguage("de");
    }

    [AvaloniaFact]
    public async Task Connections_has_one_add_button_that_offers_key_own_server_and_local()
    {
        using var f = new ControllerFixture();
        var window = MenuStructureKit.Open(f);
        MenuStructureKit.ClickSidebar(window, "connections");
        var add = MenuStructureKit.Named<Button>(window, "AddConnectionButton");
        Assert.Equal("Server oder Anbieter hinzufügen …", Avalonia.Automation.AutomationProperties.GetName(add));
        // Nur noch ein Hinzufügen-Knopf auf der Seite (vorher drei).
        Assert.Single(window.GetLogicalDescendants().OfType<Button>(), b => b.Name is "AddConnectionButton" or "AddOwnServerButton" or "AddProviderButton" or "AddServerButton");

        ModesUiKit.Click(window, add);
        var flyout = (MenuFlyout)add.Flyout!;
        Assert.True(flyout.IsOpen);
        var items = flyout.Items.OfType<MenuItem>().ToList();
        Assert.Equal(["Mit API-Key: Online-Anbieter", "Eigener Server (Key optional)", "Ohne Key, lokal: lokaler Server"], items.Select(i => (string)i.Header!));
        MenuStructureKit.Shot(window, "verbindungen-hinzufuegen");

        var page = (ConnectionsPageViewModel)window.Shell!.SelectedPage!;
        foreach (var item in items)
        {
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }
        await window.Settings!.Pending;
        ModesUiKit.Settle(window);
        Assert.Equal([false, true], page.Rows.Select(r => r.KeyOptional));
        Assert.Single(page.Local.Servers);
        window.Close();
    }
}
