using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Tests.Help;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.ViewModels;
using WhisperLoom.App.Views;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.ReviewFix;

/// <summary>
/// X-9 (WD-FIXES): Bei 900 px Fensterbreite ragte der Modus-Knopf der Bühne rechts über den Inhaltsbereich (die Tour
/// rendert deshalb mit 1040 px). Geprüft bis zur Mindestbreite 720 px, deutsch und englisch, mit langem Modusnamen:
/// jeder sichtbare Knopf und Chip im Kopf liegt ganz im Inhaltsbereich (Fenster minus Rand 24 px).
/// </summary>
public sealed class ReviewFixStageWidthTest
{
    private const double Margin = 24;

    private static StageWindow Open(ControllerFixture f, double width)
    {
        var window = new StageWindow(new StageViewModel(f.Controller, () => { })) { Width = width, Height = 700 };
        window.Show();
        ModesUiKit.Settle(window);
        return window;
    }

    private static IEnumerable<Control> HeaderControls(StageWindow window) =>
        new[] { "SettingsButton", "HelpButton", "StageButton", "LanguageRun", "ZoomOutButton", "ZoomInButton", "DarkSwitch", "ToggleButton" }
            .Select(n => window.GetVisualDescendants().OfType<Control>().First(c => c.Name == n))
            .Select(c => c.Name == "LanguageRun" ? (Control)c.GetVisualParent()! : c);

    [AvaloniaTheory]
    [InlineData(900, "de", false)]
    [InlineData(720, "de", false)]
    [InlineData(900, "en", false)]
    [InlineData(720, "en", false)]
    [InlineData(900, "de", true)]
    [InlineData(720, "de", true)]
    [InlineData(800, "en", true)]
    public void X9_stage_header_stays_inside_the_content_down_to_the_minimum_width(double width, string language, bool longName)
    {
        Loc.Instance.SetLanguage(language);
        var settings = new WhisperLoomSettings
        {
            Refine = new RefineSettings
            {
                PromptEnabled = true,
                CustomModes = [new CustomMode { Id = "lang", Name = "Sehr langer Modusname für Briefe", Instruction = "Brief." }],
                CustomActive = longName ? "lang" : "",
            },
        };
        using var f = new ControllerFixture(settings);
        var window = Open(f, width);

        foreach (var control in HeaderControls(window).Where(c => c.IsEffectivelyVisible))
        {
            var topLeft = control.TranslatePoint(new Point(0, 0), window)!.Value;
            var right = topLeft.X + control.Bounds.Width;
            Assert.True(topLeft.X >= Margin - 0.5 && right <= width - Margin + 0.5,
                $"{control.Name ?? control.GetType().Name}: {topLeft.X:0.#}..{right:0.#} bei {width} px ({language})");
        }
        HelpButtonTest.Snap(window, $"WD-FIXES-X-9-{width:0}-{language}{(longName ? "-lang" : "")}.png");
        window.Close();
        Loc.Instance.SetLanguage("de");
    }
}
