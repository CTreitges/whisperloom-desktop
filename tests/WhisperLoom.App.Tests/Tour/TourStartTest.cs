using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;
using WhisperLoom.App.Setup;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.Tests.Setup;
using WhisperLoom.App.Views.Tour;

namespace WhisperLoom.App.Tests.Tour;

/// <summary>
/// WD-TOUR, Start von selbst – über die echten Fenster und denselben <see cref="TourHost"/> wie die App: nach der ersten
/// Einrichtung erscheint die ganze Tour, „Tour überspringen“ speichert „gesehen“ mit Versionsstand (von der Platte neu gelesen);
/// ein bestehender Nutzer bekommt genau einmal „Neu: Tour ansehen?“ mit den neuen Schritten.
/// </summary>
public sealed class TourStartTest : IDisposable
{
    private readonly Action? _previous = TourLauncher.Handler;
    private readonly string _language = Loc.Instance.Language;

    public TourStartTest() => Loc.Instance.SetLanguage("de");

    public void Dispose()
    {
        TourLauncher.Handler = _previous;
        Loc.Instance.SetLanguage(_language);
    }

    private static int FullCount => TourCatalog.For(TourMode.Full, 0, OperatingSystem.IsWindows()).Count;

    [AvaloniaFact]
    public async Task Tour_starts_after_the_first_setup_and_skip_saves_the_seen_version()
    {
        using var s = new SetupFixture();
        var host = new TourHost(s.F.Controller);
        var setup = await TourKit.SetupAtDoneAsync(s);
        host.AfterSetup(setup, s.State);
        Assert.Null(host.Window);

        ModesUiKit.Click(setup, setup.FindControl<Button>("FinishButton")!);
        await TourKit.UntilAsync(() => !setup.IsVisible);

        Assert.True(s.State.Done);
        var tour = host.Window;
        Assert.NotNull(tour);
        Assert.True(tour.IsVisible, "Tour-Fenster nach der Einrichtung nicht offen");
        ModesUiKit.Settle(tour);
        Assert.False(tour.Tour!.IsOffer);
        Assert.True(TourKit.Named<Grid>(tour, "StepsPanel").IsEffectivelyVisible);
        Assert.Equal(FullCount, tour.Tour.StepItems.Count);
        Assert.Equal(Loc.Instance["Tour_tray_Title"], TourKit.Named<TextBlock>(tour, "StepTitle").Text);
        // Offen heißt noch nicht gesehen: erst das Schließen speichert.
        Assert.Equal(0, TourKit.SeenOnDisk(s.F.DataDir));
        TourKit.Snap(tour, "erststart");

        ModesUiKit.Click(tour, TourKit.Named<Button>(tour, "SkipButton"));

        Assert.False(tour.IsVisible);
        Assert.Null(host.Window);
        Assert.Equal(TourCatalog.Version, TourKit.SeenOnDisk(s.F.DataDir));
        Assert.Equal(TourCatalog.Version, host.SeenVersion);
    }

    [AvaloniaFact]
    public void Tour_offer_reaches_an_existing_user_exactly_once()
    {
        var (f, state) = TourKit.ExistingUser();
        using var fixture = f;
        // Alte Datei ohne das Feld: gilt als „nie gesehen“.
        Assert.Equal(0, TourKit.SeenOnDisk(f.DataDir));
        var host = new TourHost(f.Controller);

        Assert.True(host.OfferOnStart(state));

        var offer = host.Window;
        Assert.NotNull(offer);
        ModesUiKit.Settle(offer);
        Assert.True(offer.IsVisible);
        Assert.True(offer.Tour!.IsOffer);
        var title = TourKit.Named<TextBlock>(offer, "OfferTitle");
        Assert.True(title.IsEffectivelyVisible);
        Assert.Equal("Neu: Tour ansehen?", title.Text);
        Assert.False(TourKit.Named<Grid>(offer, "StepsPanel").IsEffectivelyVisible);
        TourKit.Snap(offer, "angebot");

        ModesUiKit.Click(offer, TourKit.Named<Button>(offer, "OfferSkipButton"));

        Assert.False(offer.IsVisible);
        Assert.Equal(TourCatalog.Version, TourKit.SeenOnDisk(f.DataDir));

        // Zweiter Start: neuer Controller mit dem Stand von der Platte, neuer Host – kein Angebot, kein Fenster.
        using var second = new ControllerFixture(new SettingsStore(f.DataDir).Load());
        var again = new TourHost(second.Controller);
        Assert.False(again.OfferOnStart(state));
        Assert.Null(again.Window);
    }

    [AvaloniaFact]
    public void Tour_offer_accepted_shows_only_the_new_steps_and_finishing_saves()
    {
        var (f, state) = TourKit.ExistingUser();
        using var fixture = f;
        var host = new TourHost(f.Controller);
        host.OfferOnStart(state);
        var tour = host.Window!;
        ModesUiKit.Settle(tour);

        ModesUiKit.Click(tour, TourKit.Named<Button>(tour, "OfferStartButton"));

        Assert.False(tour.Tour!.IsOffer);
        Assert.True(TourKit.Named<Grid>(tour, "StepsPanel").IsEffectivelyVisible);
        Assert.False(TourKit.Named<TextBlock>(tour, "OfferTitle").IsEffectivelyVisible);
        // Nach dem Update nur das Neue (T-5 bis T-8) und der Abschluss (T-10).
        Assert.Equal(["instruct", "prompt", "slots", "custom", "help"], tour.Tour.StepItems.Select(i => i.Step.Id));
        TourKit.Snap(tour, "angebot-annehmen");
        Assert.Equal(0, TourKit.SeenOnDisk(f.DataDir));

        while (!tour.Tour.IsLast)
        {
            ModesUiKit.Click(tour, TourKit.Named<Button>(tour, "NextButton"));
        }
        ModesUiKit.Click(tour, TourKit.Named<Button>(tour, "FinishButton"));

        Assert.False(tour.IsVisible);
        Assert.Equal(TourCatalog.Version, TourKit.SeenOnDisk(f.DataDir));
        Assert.False(new TourHost(f.Controller).OfferOnStart(state));
    }

    [AvaloniaFact]
    public async Task Tour_does_not_start_when_setup_is_postponed_or_run_again()
    {
        // „Später fortsetzen“: Einrichtung nicht erledigt, also keine Tour und beim nächsten Start kein Angebot.
        using (var s = new SetupFixture())
        {
            var host = new TourHost(s.F.Controller);
            var setup = await TourKit.SetupAtDoneAsync(s);
            host.AfterSetup(setup, s.State);
            await s.Vm.Later();
            await TourKit.UntilAsync(() => !setup.IsVisible);
            Assert.False(s.State.Done);
            Assert.Null(host.Window);
            Assert.False(host.OfferOnStart(s.State));
        }

        // Erneute Einrichtung eines bestehenden Nutzers (System › Einführung): „Fertig“ startet keine Tour.
        using (var s = new SetupFixture())
        {
            s.State.MarkDone();
            var host = new TourHost(s.F.Controller);
            var setup = await TourKit.SetupAtDoneAsync(s);
            host.AfterSetup(setup, s.State);
            ModesUiKit.Click(setup, setup.FindControl<Button>("FinishButton")!);
            await TourKit.UntilAsync(() => !setup.IsVisible);
            Assert.Null(host.Window);
        }
    }

    [AvaloniaFact]
    public async Task Tour_seen_from_the_done_page_is_kept_by_finish_and_not_shown_twice()
    {
        using var s = new SetupFixture();
        var host = new TourHost(s.F.Controller);
        TourLauncher.Handler = () => host.Open();
        var setup = await TourKit.SetupAtDoneAsync(s);
        host.AfterSetup(setup, s.State);

        // „Kurze Tour ansehen“ auf der Abschlussseite, Tour schließen, dann „Fertig“.
        ModesUiKit.Click(setup, TourKit.Named<Button>(setup, "DoneTourButton"));
        var tour = host.Window;
        Assert.NotNull(tour);
        ModesUiKit.Settle(tour);
        ModesUiKit.Click(tour, TourKit.Named<Button>(tour, "SkipButton"));
        Assert.Equal(TourCatalog.Version, TourKit.SeenOnDisk(s.F.DataDir));

        ModesUiKit.Click(setup, setup.FindControl<Button>("FinishButton")!);
        await TourKit.UntilAsync(() => !setup.IsVisible);

        Assert.True(s.State.Done);
        Assert.Null(host.Window);
        // „Fertig“ speichert die Einstellungen der Einrichtung: der Tour-Stand bleibt dabei erhalten.
        Assert.Equal(TourCatalog.Version, TourKit.SeenOnDisk(s.F.DataDir));
    }

    [AvaloniaFact]
    public async Task Tour_seen_from_the_done_page_is_kept_when_setup_is_postponed()
    {
        using var s = new SetupFixture();
        var host = new TourHost(s.F.Controller);
        TourLauncher.Handler = () => host.Open();
        var setup = await TourKit.SetupAtDoneAsync(s);
        host.AfterSetup(setup, s.State);
        ModesUiKit.Click(setup, TourKit.Named<Button>(setup, "DoneTourButton"));
        host.Window!.Close();
        Assert.Equal(TourCatalog.Version, TourKit.SeenOnDisk(s.F.DataDir));

        // „Später fortsetzen“ speichert wie „Fertig“ die ganze Kopie der Einrichtung.
        await s.Vm.Later();
        await TourKit.UntilAsync(() => !setup.IsVisible);

        Assert.False(s.State.Done);
        Assert.Null(host.Window);
        Assert.Equal(TourCatalog.Version, TourKit.SeenOnDisk(s.F.DataDir));
    }
}
