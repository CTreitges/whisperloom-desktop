using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using WhisperLoom.App.Design;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Setup;
using WhisperLoom.App.Tests.Help;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.Tests.Setup;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.ReviewFix;

/// <summary>
/// R-19 (WD-FIXES): Die erste Einrichtung wählt im Schritt „Modus“ „Glätten“ vor, wenn der Anbieter ein Textmodell hat;
/// sonst „Aus“ mit einem Satz Grund. Eine schon erledigte Einrichtung und ein gespeicherter anderer Modus bleiben
/// unberührt. Weg: echtes Einrichtungsfenster, Klicks auf „Weiter“ und „Fertig“, gespeicherte Einstellung neu gelesen.
/// </summary>
public sealed class ReviewFixSetupStageTest
{
    private static SetupWindow Open(SetupFixture s)
    {
        var window = new SetupWindow(s.Vm);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static T Named<T>(Window window, string name) where T : Control =>
        window.FindControl<T>(name) ?? throw new InvalidOperationException(name);

    private static void ClickNextUntil(SetupWindow window, SetupFixture s, Func<bool> done)
    {
        for (var i = 0; i < 12 && !done(); i++)
        {
            ModesUiKit.Click(window, Named<Button>(window, "NextButton"));
            Dispatcher.UIThread.RunJobs();
        }
        Assert.True(done(), s.Vm.Current.ToString());
    }

    private static async Task<WhisperLoomSettings> FinishAsync(SetupWindow window, SetupFixture s)
    {
        ClickNextUntil(window, s, () => s.Vm.IsLast);
        ModesUiKit.Click(window, Named<Button>(window, "FinishButton"));
        for (var i = 0; i < 50 && s.Closed == 0; i++)
        {
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();
        }
        Assert.Equal(1, s.Closed);
        return s.F.Store.Load();
    }

    private static string Selected(SetupWindow window) =>
        ((ViewModels.Choice)Named<OptionGroup>(window, "StageBox").SelectedItem!).Value;

    [AvaloniaFact]
    public async Task R19_first_setup_with_a_text_model_preselects_polish_and_saves_it()
    {
        using var s = new SetupFixture();
        var window = Open(s);

        ClickNextUntil(window, s, () => s.Vm.ShowStage);

        Assert.Equal("polish", Selected(window));
        Assert.False(Named<TextBlock>(window, "StageDefaultNote").IsVisible);
        HelpButtonTest.Snap(window, "WD-FIXES-R-19.png");
        Assert.Equal("polish", (await FinishAsync(window, s)).Refine.Stage);
    }

    [AvaloniaFact]
    public async Task R19_provider_without_text_model_keeps_off_and_says_why()
    {
        Loc.Instance.SetLanguage("de"); // andere Tests lassen sonst en stehen (CI Linux rot)
        var settings = new WhisperLoomSettings();
        settings.Stt.ProviderId = "elevenlabs";
        using var s = new SetupFixture(settings: settings);
        var window = Open(s);

        ClickNextUntil(window, s, () => s.Vm.ShowStage);

        Assert.Equal("off", Selected(window));
        var note = Named<TextBlock>(window, "StageDefaultNote");
        Assert.True(note.IsEffectivelyVisible);
        Assert.Contains("kein Textmodell", note.Text, StringComparison.Ordinal);
        HelpButtonTest.Snap(window, "WD-FIXES-R-19-ohne-textmodell.png");
        Assert.Equal("off", (await FinishAsync(window, s)).Refine.Stage);
    }

    [AvaloniaFact]
    public async Task R19_own_choice_off_stays_after_going_back_and_forth()
    {
        using var s = new SetupFixture();
        var window = Open(s);
        ClickNextUntil(window, s, () => s.Vm.ShowStage);

        s.Vm.Settings.Stage = s.Vm.Settings.Stages.First(c => c.Value == "off");
        ModesUiKit.Click(window, Named<Button>(window, "BackButton"));
        Dispatcher.UIThread.RunJobs();
        ClickNextUntil(window, s, () => s.Vm.ShowStage);

        Assert.Equal("off", Selected(window));
        Assert.Equal("off", (await FinishAsync(window, s)).Refine.Stage);
    }

    [AvaloniaFact]
    public async Task R19_setup_run_again_leaves_the_saved_off_untouched()
    {
        using var again = new SetupFixture();
        again.State.MarkDone(); // „Einrichtung starten …“ aus den Einstellungen: erledigt, „Aus“ gespeichert
        var window = Open(again);

        ClickNextUntil(window, again, () => again.Vm.ShowStage);

        Assert.Equal("off", Selected(window));
        Assert.Equal("off", (await FinishAsync(window, again)).Refine.Stage);
    }

    [AvaloniaTheory]
    [InlineData(false)] // schon vorher aktiv (Import, Firmenvorgabe)
    [InlineData(true)] // erst während der Einrichtung gewählt (Tray, Hotkey)
    public async Task Active_own_mode_survives_the_preselection(bool activatedLater)
    {
        var settings = ModesUiKit.Settings(customs: 2);
        settings.Refine.CustomActive = activatedLater ? "" : "m2";
        using var s = new SetupFixture(settings: settings);
        var window = Open(s);
        if (activatedLater)
        {
            s.F.Controller.SelectMode("custom:m2");
        }

        ClickNextUntil(window, s, () => s.Vm.ShowStage);
        var saved = (await FinishAsync(window, s)).Refine;

        Assert.Equal(("off", "m2"), (saved.Stage, saved.CustomActive));
    }

    [AvaloniaFact]
    public async Task Own_choice_of_a_stage_still_ends_the_own_mode()
    {
        var settings = ModesUiKit.Settings(customs: 2);
        settings.Refine.CustomActive = "m2";
        using var s = new SetupFixture(settings: settings);
        var window = Open(s);
        ClickNextUntil(window, s, () => s.Vm.ShowStage);

        s.Vm.Settings.Stage = s.Vm.Settings.Stages.First(c => c.Value == "beautify");
        var saved = (await FinishAsync(window, s)).Refine;

        Assert.Equal(("beautify", ""), (saved.Stage, saved.CustomActive));
    }

    [AvaloniaFact]
    public void R19_saved_other_mode_stays_on_first_setup()
    {
        var settings = new WhisperLoomSettings { Refine = new RefineSettings { Stage = "summarize" } };
        using var s = new SetupFixture(settings: settings);
        var window = Open(s);

        ClickNextUntil(window, s, () => s.Vm.ShowStage);

        Assert.Equal("summarize", Selected(window));
    }
}
