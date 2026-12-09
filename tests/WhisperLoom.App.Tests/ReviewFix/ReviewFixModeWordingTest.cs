using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Tests.Help;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.Tests.Settings;
using WhisperLoom.App.ViewModels;
using WhisperLoom.App.Views;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.ReviewFix;

/// <summary>
/// X-7 (WD-FIXES, Vertrag Nachtrag V1 F3): sichtbar heißt es „Modus“ (en „Mode“) statt „Stufe“ (en „stage“). Geprüft über
/// die echten Fenster: Chip der Bühne, Schalter auf der Seite „Modi“ und alle sichtbaren Texte jeder Einstellungsseite.
/// </summary>
public sealed class ReviewFixModeWordingTest
{
    private static IEnumerable<string> VisibleTexts(Window window) =>
        window.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text))
            .Select(t => t.Text!);

    [AvaloniaTheory]
    [InlineData("de", "Modus: Glätten")]
    [InlineData("en", "Mode: Polish")]
    public void X7_stage_chip_says_mode(string language, string expected)
    {
        Loc.Instance.SetLanguage(language);
        using var f = new ControllerFixture(new WhisperLoomSettings { Language = language, Refine = new RefineSettings { Stage = "polish" } });
        var window = new StageWindow(new StageViewModel(f.Controller, () => { }, () => { })) { Width = 1200, Height = 700 };
        window.Show();
        ModesUiKit.Settle(window);

        Assert.Equal(expected, ModesUiKit.Named<TextBlock>(window, "StageRun").Text);
        Assert.DoesNotContain(VisibleTexts(window), t => t.Contains("Stufe", StringComparison.Ordinal));
        window.Close();
        Loc.Instance.SetLanguage("de");
    }

    [AvaloniaTheory]
    [InlineData("de", "Modus „Prompt“ anbieten")]
    [InlineData("en", "Offer the “Prompt” mode")]
    public void X7_prompt_switch_on_the_modes_page_says_mode(string language, string expected)
    {
        Loc.Instance.SetLanguage(language);
        using var f = new ControllerFixture(ModesUiKit.Settings(customs: 1));
        var window = new SettingsWindow(new SettingsViewModel(f.Controller, new MemorySecretStore(), new FakeAccessChecker())) { Width = 900, Height = 1100 };
        window.Show();
        SettingsUi.Show(window, "modes");

        var row = SettingsUi.Row(window, "refine.promptEnabled");
        Assert.Contains(expected, row.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
        HelpButtonTest.Snap(window, $"WD-FIXES-X-7-{language}.png");
        window.Close();
        Loc.Instance.SetLanguage("de");
    }

    [AvaloniaFact]
    public void X7_no_settings_page_shows_the_word_stufe()
    {
        Loc.Instance.SetLanguage("de");
        using var f = new ControllerFixture(ModesUiKit.Settings(customs: 1, unlocked: false));
        var window = new SettingsWindow(new SettingsViewModel(f.Controller, new MemorySecretStore(), new FakeAccessChecker())) { Width = 900, Height = 1400 };
        window.Show();

        var hits = new List<string>();
        foreach (var page in SettingsUi.PageIds)
        {
            SettingsUi.Show(window, page);
            hits.AddRange(VisibleTexts(window).Where(t => t.Contains("Stufe", StringComparison.Ordinal)).Select(t => $"{page}: {t}"));
        }
        Assert.True(hits.Count == 0, string.Join("\n", hits));
        window.Close();
    }
}
