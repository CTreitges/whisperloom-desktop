using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Setup;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.Tests.Settings;
using WhisperLoom.App.Tests.Setup;
using WhisperLoom.App.Tray;
using WhisperLoom.App.ViewModels;
using WhisperLoom.App.ViewModels.Settings;
using WhisperLoom.App.Views;
using WhisperLoom.App.Views.Help;

namespace WhisperLoom.App.Tests.Help;

/// <summary>
/// WD-HELP (R-1, R-2, Hilfe-Konzept 1–3): Der Knopf „Hilfe“ mit Symbol und Text steht oben rechts in Einstellungen, Bühne,
/// Einrichtung und Verlauf; ein echter Klick (Headless-Maus) öffnet über <see cref="HelpHost"/> – denselben Weg wie die App –
/// das echte Hilfe-Fenster, und der passende Abschnitt ist sichtbar. Das Tray-Menü-Modell öffnet die Übersicht.
/// </summary>
public sealed class HelpButtonTest : IDisposable
{
    private readonly Action<string>? _previous = HelpLauncher.Handler;
    private readonly HelpHost _help = new(() => new HelpViewModel());

    public HelpButtonTest()
    {
        Loc.Instance.SetLanguage("de");
        HelpLauncher.Install();
        HelpLauncher.Handler = _help.Open;
    }

    public void Dispose()
    {
        _help.Window?.Close();
        HelpLauncher.Handler = _previous;
    }

    /// <summary>Hilfe-Fenster ist offen, zeigt den Abschnitt <paramref name="topic"/> und dessen Titel ist sichtbar.</summary>
    private void AssertShows(string topic)
    {
        var window = _help.Window;
        Assert.NotNull(window);
        Assert.True(window.IsVisible, "Hilfe-Fenster nicht offen");
        ModesUiKit.Settle(window);
        Assert.Equal(topic, window.Help!.SelectedSection!.Id);
        var title = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "SectionTitle");
        Assert.True(title.IsEffectivelyVisible, "Abschnitt nicht sichtbar");
        Assert.Equal(window.Help.SelectedSection.Title, title.Text);
    }

    /// <summary>
    /// Bild des Bedienwegs (Headless-Rendern des echten Fensters) nach <c>WLD_SCREENSHOT_DIR</c>; ohne die Variable nichts.
    /// </summary>
    internal static void Snap(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("WLD_SCREENSHOT_DIR") is not { Length: > 0 } dir)
        {
            return;
        }
        ModesUiKit.Settle(window);
        Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick(30);
        Dispatcher.UIThread.RunJobs();
        var frame = Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(window) ?? throw new InvalidOperationException("kein Frame");
        Directory.CreateDirectory(dir);
        frame.Save(Path.Combine(dir, name), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    }

    /// <summary>Der Knopf zeigt das Wort „Hilfe“ sichtbar (nicht nur ein „?“ mit Tooltip).</summary>
    private static void AssertLabelled(Button button)
    {
        Assert.True(button.IsEffectivelyVisible, button.Name);
        Assert.Contains(button.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Hilfe" && t.IsEffectivelyVisible);
    }

    private static SettingsWindow Settings(ControllerFixture f)
    {
        SettingsShellViewModel.LastPage = "dictation";
        var window = new SettingsWindow(new SettingsViewModel(f.Controller, new MemorySecretStore(), new FakeAccessChecker()));
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    [AvaloniaFact]
    public void HelpButton_in_the_settings_page_header_opens_the_section_of_the_page()
    {
        using var f = new ControllerFixture();
        var window = Settings(f);
        foreach (var (page, topic) in new[] { ("dictation", "hotkeys"), ("modes", "modes"), ("connections", "providers") })
        {
            var view = SettingsUi.Show(window, page);
            var help = view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PART_Help");
            AssertLabelled(help);
            // Oben rechts: rechts vom Seitentitel, in der oberen Zeile der Seite.
            var title = view.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == window.Shell!.Page(page).Title);
            Assert.True(help.TranslatePoint(default, window)!.Value.X > title.TranslatePoint(default, window)!.Value.X, page);
            if (page == "modes")
            {
                Snap(window, "WD-HELP-einstellungen-knopf.png");
            }
            ModesUiKit.Click(window, help);
            AssertShows(topic);
            if (page == "modes")
            {
                Snap(_help.Window!, "WD-HELP-einstellungen-hilfe-modi.png");
            }
        }
        window.Close();
    }

    [AvaloniaFact]
    public void HelpButton_in_the_settings_sidebar_is_an_action_and_opens_the_current_page_section()
    {
        using var f = new ControllerFixture();
        var window = Settings(f);
        var help = window.FindControl<Button>("HelpNavButton")!;
        AssertLabelled(help);
        // R-2: sieht aus wie ein Knopf (Rahmen), nicht wie ein wählbarer Seiteneintrag.
        Assert.Contains("secondary", help.Classes);
        Assert.DoesNotContain("sideNav", help.Classes);
        // Platz für „Tour ansehen“ (WD-TOUR) ist vorbereitet, aber leer und unsichtbar.
        var tourSlot = window.FindControl<ContentControl>("TourNavSlot")!;
        Assert.Null(tourSlot.Content);
        Assert.False(tourSlot.IsVisible);

        SettingsUi.Show(window, "modes");
        ModesUiKit.Click(window, help);
        AssertShows("modes");
        window.Close();
    }

    [AvaloniaFact]
    public void HelpButton_on_the_stage_sits_next_to_settings_and_opens_dictating()
    {
        using var f = new ControllerFixture();
        var stage = new StageWindow(new StageViewModel(f.Controller, () => { }, () => { }));
        stage.Show();
        ModesUiKit.Settle(stage);
        var help = stage.FindControl<Button>("HelpButton")!;
        var settings = stage.FindControl<Button>("SettingsButton")!;
        AssertLabelled(help);
        Assert.Equal("Hilfe", AutomationProperties.GetName(help));
        // R-1: rechts neben „Einstellungen“, in derselben Zeile.
        var at = help.TranslatePoint(default, stage)!.Value;
        var settingsAt = settings.TranslatePoint(default, stage)!.Value;
        Assert.True(at.X > settingsAt.X, $"Hilfe {at.X} rechts von Einstellungen {settingsAt.X}");
        Assert.True(Math.Abs(at.Y - settingsAt.Y) < settings.Bounds.Height, "gleiche Zeile");

        Snap(stage, "WD-HELP-buehne-knopf.png");
        ModesUiKit.Click(stage, help);
        AssertShows("dictation");
        stage.Close();
    }

    [AvaloniaFact]
    public void HelpButton_in_setup_and_history_shows_the_word_and_opens_the_section()
    {
        using var s = new SetupFixture();
        var setup = new SetupWindow(s.Vm);
        setup.Show();
        while (s.Vm.Current != SetupStep.Stage)
        {
            s.Vm.Next();
        }
        ModesUiKit.Settle(setup);
        var setupHelp = setup.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "HelpButton");
        AssertLabelled(setupHelp);
        ModesUiKit.Click(setup, setupHelp);
        AssertShows("modes");
        setup.Close();

        using var f = new ControllerFixture();
        var actions = new WhisperLoom.App.Features.History.HistoryActions(_ => Task.FromResult(true), _ => Task.FromResult("Pasted"), null,
            f.Controller.EditHistoryAsync, [("polish", "Glätten")]);
        var history = new HistoryWindow(new WhisperLoom.App.Features.History.HistoryViewModel(f.History, actions));
        history.Show();
        ModesUiKit.Settle(history);
        var historyHelp = history.FindControl<Button>("HelpButton")!;
        AssertLabelled(historyHelp);
        ModesUiKit.Click(history, historyHelp);
        AssertShows("history");
        history.Close();
    }

    /// <summary>Tray-Menü-Modell: „Hilfe und Tour“ ruft „help“; die App öffnet damit die Übersicht (App.Open, Fall "help").</summary>
    [AvaloniaFact]
    public void HelpButton_tray_entry_opens_the_overview_with_the_short_card()
    {
        using var f = new ControllerFixture();
        var tray = new TrayMenu(f.Controller, what =>
        {
            if (what == "help")
            {
                HelpLauncher.Open(HelpCatalog.Overview);
            }
        });
        var entry = tray.Menu.Items.OfType<NativeMenuItem>().Single(i => i.Header == Loc.Instance["Tray_Help"]);
        ((IRelayCommand)entry.Command!).Execute(null);

        AssertShows(HelpCatalog.Overview);
        var card = _help.Window!.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "ShortCard");
        Assert.True(card.IsEffectivelyVisible);
        Snap(_help.Window!, "WD-HELP-tray-hilfe.png");
    }
}
