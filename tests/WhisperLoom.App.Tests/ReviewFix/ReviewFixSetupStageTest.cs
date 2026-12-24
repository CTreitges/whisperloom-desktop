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
        Loc.Instance.SetLanguage("de");
        var settings = ModesUiKit.Settings(customs: 2);
        settings.Refine.CustomActive = activatedLater ? "" : "m2";
        using var s = new SetupFixture(settings: settings);
        var window = Open(s);
        if (activatedLater)
        {
            s.F.Controller.SelectMode("custom:m2");
        }

        ClickNextUntil(window, s, () => s.Vm.ShowStage);

        // Der Schritt zeigt, was gilt: keine Stufe, dafür den eigenen Modus beim Namen.
        Assert.Null(Named<OptionGroup>(window, "StageBox").SelectedItem);
        Assert.DoesNotContain(Named<OptionGroup>(window, "StageBox").Buttons, b => b.IsChecked == true);
        var note = Named<TextBlock>(window, "StageDefaultNote");
        Assert.True(note.IsEffectivelyVisible);
        Assert.Contains("„Modus 2“", note.Text, StringComparison.Ordinal);
        var saved = (await FinishAsync(window, s)).Refine;
        Assert.Equal(("off", "m2"), (saved.Stage, saved.CustomActive));
    }

    /// <summary>Einstellungen neben der offenen Einrichtung: freigeschaltet, Modus angelegt und aktiviert. Die Kopie kennt beides nicht.</summary>
    [AvaloniaTheory]
    [InlineData(null, "off", "neu")]
    [InlineData("off", "off", "")] // im Schritt selbst gewählt: beendet ihn
    public async Task An_own_mode_created_while_the_setup_is_open_survives_the_preselection(string? pick, string stage, string active)
    {
        Loc.Instance.SetLanguage("de");
        using var s = new SetupFixture(settings: ModesUiKit.Settings(customs: 0, unlocked: false));
        var window = Open(s);
        var live = s.F.Controller.Settings.Refine;
        live.PromptEnabled = true;
        live.CustomModes.Add(new CustomMode { Id = "neu", Name = "Neuer Modus", Instruction = "Schreib kurz." });
        s.F.Controller.SelectMode("custom:neu");

        ClickNextUntil(window, s, () => s.Vm.ShowStage);

        Assert.Null(Named<OptionGroup>(window, "StageBox").SelectedItem);
        Assert.Contains("„Neuer Modus“", Named<TextBlock>(window, "StageDefaultNote").Text, StringComparison.Ordinal);
        if (pick is not null)
        {
            Pick(window, pick);
            Assert.Equal(pick, Selected(window));
        }
        var saved = (await FinishAsync(window, s)).Refine;
        Assert.Equal((stage, active, true, 1), (saved.Stage, saved.CustomActive, saved.PromptEnabled, saved.CustomModes.Count));
    }

    private static void Pick(SetupWindow window, string stage)
    {
        var box = Named<OptionGroup>(window, "StageBox");
        box.Buttons.Single(b => ((ViewModels.Choice)box.ItemFromContainer(b)!).Value == stage).IsChecked = true;
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaTheory]
    [InlineData("off", "off")] // gespeichert ist schon „Aus“: trotzdem direkt wählbar
    [InlineData("off", "beautify", "off")]
    [InlineData("beautify", "beautify")]
    public async Task Own_choice_ends_the_own_mode_and_stays_after_going_back_and_forth(string expected, params string[] picks)
    {
        Loc.Instance.SetLanguage("de");
        var settings = ModesUiKit.Settings(customs: 2);
        settings.Refine.CustomActive = "m2";
        using var s = new SetupFixture(settings: settings);
        var window = Open(s);
        ClickNextUntil(window, s, () => s.Vm.ShowStage);

        foreach (var stage in picks)
        {
            Pick(window, stage);
        }
        Assert.Equal(expected, Selected(window));
        Assert.False(Named<TextBlock>(window, "StageDefaultNote").IsVisible);
        ModesUiKit.Click(window, Named<Button>(window, "BackButton"));
        Dispatcher.UIThread.RunJobs();
        ClickNextUntil(window, s, () => s.Vm.ShowStage);

        Assert.Equal(expected, Selected(window));
        var saved = (await FinishAsync(window, s)).Refine;
        Assert.Equal((expected, ""), (saved.Stage, saved.CustomActive));
    }

    /// <summary>Nicht freigeschaltet gilt der eigene Modus nicht, also auch keine Ausnahme von der Vorwahl.</summary>
    [AvaloniaFact]
    public void A_custom_mode_that_does_not_apply_does_not_stop_the_preselection()
    {
        var settings = ModesUiKit.Settings(customs: 2, unlocked: false);
        settings.Refine.CustomActive = "m2";
        using var s = new SetupFixture(settings: settings);
        var window = Open(s);

        ClickNextUntil(window, s, () => s.Vm.ShowStage);

        Assert.Equal("polish", Selected(window));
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
