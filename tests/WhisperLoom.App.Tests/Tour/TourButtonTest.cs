using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Setup;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.Tests.Settings;
using WhisperLoom.App.Tests.Setup;
using WhisperLoom.App.ViewModels;
using WhisperLoom.App.ViewModels.Settings;
using WhisperLoom.App.Views;
using WhisperLoom.App.Views.Help;
using WhisperLoom.App.Views.Tour;

namespace WhisperLoom.App.Tests.Tour;

/// <summary>
/// WD-TOUR, Einstiege: Der Tour-Knopf steht in den Einstellungen neben „Hilfe“, in der Hilfe-Übersicht („Tour starten“), auf
/// der Seite System unter „Einführung“ und auf der Abschlussseite der Einrichtung. Ein echter Klick (Headless-Maus) öffnet über
/// <see cref="TourHost"/> – denselben Weg wie die App – die ganze Tour, auch wenn sie schon gesehen wurde.
/// </summary>
public sealed class TourButtonTest : IDisposable
{
    private readonly Action? _previous = TourLauncher.Handler;
    private readonly string _language = Loc.Instance.Language;
    private readonly ControllerFixture _f = new();
    private readonly TourHost _host;

    public TourButtonTest()
    {
        Loc.Instance.SetLanguage("de");
        _host = new TourHost(_f.Controller);
        TourLauncher.Handler = () => _host.Open();
    }

    public void Dispose()
    {
        _host.Window?.Close();
        TourLauncher.Handler = _previous;
        Loc.Instance.SetLanguage(_language);
        _f.Dispose();
    }

    /// <summary>Die ganze Tour ist offen und zeigt ihren ersten Schritt; danach wieder zu.</summary>
    private void AssertTourOpensAndClose()
    {
        var tour = _host.Window;
        Assert.NotNull(tour);
        ModesUiKit.Settle(tour);
        Assert.True(tour.IsVisible, "Tour-Fenster nicht offen");
        Assert.False(tour.Tour!.IsOffer);
        Assert.Equal(0, tour.Tour.Index);
        Assert.Equal(TourCatalog.For(TourMode.Full, 0, OperatingSystem.IsWindows()).Count, tour.Tour.StepItems.Count);
        Assert.True(TourKit.Named<TextBlock>(tour, "StepTitle").IsEffectivelyVisible);
        tour.Close();
        Assert.Null(_host.Window);
    }

    private SettingsWindow Settings()
    {
        SettingsShellViewModel.LastPage = "dictation";
        var window = new SettingsWindow(new SettingsViewModel(_f.Controller, new MemorySecretStore(), new FakeAccessChecker()));
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    [AvaloniaFact]
    public void Tour_button_in_settings_sits_next_to_help_and_opens_the_tour()
    {
        var window = Settings();
        ModesUiKit.Settle(window);
        var tour = TourKit.Named<Button>(window, "TourNavButton");
        var help = window.FindControl<Button>("HelpNavButton")!;
        Assert.True(tour.IsEffectivelyVisible);
        Assert.Contains(tour.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Tour" && t.IsEffectivelyVisible);
        // Neben „Hilfe“: rechts davon, in derselben Zeile der Seitenleiste.
        var at = tour.TranslatePoint(default, window)!.Value;
        var helpAt = help.TranslatePoint(default, window)!.Value;
        Assert.True(at.X >= helpAt.X + help.Bounds.Width, $"Tour {at.X} rechts von Hilfe {helpAt.X}+{help.Bounds.Width}");
        Assert.True(Math.Abs(at.Y - helpAt.Y) < help.Bounds.Height, "gleiche Zeile");
        TourKit.Snap(window, "knopf");

        ModesUiKit.Click(window, tour);
        AssertTourOpensAndClose();

        // Jederzeit: auch wenn die Tour schon gesehen ist, öffnet der Knopf wieder die ganze Tour.
        Assert.Equal(TourCatalog.Version, _host.SeenVersion);
        ModesUiKit.Click(window, tour);
        AssertTourOpensAndClose();
        window.Close();
    }

    [AvaloniaFact]
    public void Tour_button_on_the_system_page_sits_in_the_intro_group()
    {
        var window = Settings();
        var view = SettingsUi.Show(window, "system");
        var button = TourKit.Named<Button>(view, "OpenTourButton");
        var group = view.GetVisualDescendants().OfType<Control>().Single(c => c.Name == "IntroGroup");
        Assert.True(group.IsVisualAncestorOf(button));
        // „Tour ansehen“ und „Einrichtung starten …“ stehen in derselben Gruppe.
        Assert.True(group.IsVisualAncestorOf(TourKit.Named<Button>(view, "OpenSetupButton")));

        ModesUiKit.Click(window, button);
        AssertTourOpensAndClose();
        window.Close();
    }

    [AvaloniaFact]
    public void Tour_button_in_the_help_overview_starts_the_tour()
    {
        var help = new HelpWindow(new HelpViewModel());
        help.Show();
        help.ShowTopic(HelpCatalog.Overview);
        ModesUiKit.Settle(help);
        var card = TourKit.Named<Border>(help, "ShortCard");
        var button = TourKit.Named<Button>(help, "TourStartButton");
        Assert.True(card.IsVisualAncestorOf(button));
        Assert.Contains(button.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Tour starten" && t.IsEffectivelyVisible);

        ModesUiKit.Click(help, button);
        AssertTourOpensAndClose();
        help.Close();
    }

    [AvaloniaFact]
    public async Task Tour_button_on_the_setup_done_page_opens_the_tour_and_names_the_help()
    {
        using var s = new SetupFixture();
        var setup = await TourKit.SetupAtDoneAsync(s);
        var hint = TourKit.Named<TextBlock>(setup, "DoneGuideHelp");
        Assert.True(hint.IsEffectivelyVisible);
        Assert.Contains("F1", hint.Text);
        var button = TourKit.Named<Button>(setup, "DoneTourButton");
        Assert.Contains(button.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Kurze Tour ansehen" && t.IsEffectivelyVisible);

        ModesUiKit.Click(setup, button);
        AssertTourOpensAndClose();
        // Die Einrichtung bleibt dabei offen und unverändert auf der Abschlussseite.
        Assert.True(setup.IsVisible);
        Assert.Equal(SetupStep.Done, s.Vm.Current);
        setup.Close();
    }
}
