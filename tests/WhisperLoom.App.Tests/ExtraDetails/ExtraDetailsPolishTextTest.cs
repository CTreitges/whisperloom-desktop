using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using WhisperLoom.App.Design;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Setup;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.Tests.Ux;
using static WhisperLoom.App.Tests.ExtraDetails.ExtraDetailsKit;

namespace WhisperLoom.App.Tests.ExtraDetails;

/// <summary>
/// R-24 (EXTRA-DETAILS) in den echten Fenstern: „Glätten“ endet nicht mehr mit „(Bereinigung unten)“ — weder im Assistenten
/// (dort gibt es kein „unten“) noch auf „Modi“ (dieselbe Liste; die Gruppe „Bereinigung“ liegt auf „Text“).
/// </summary>
public sealed class ExtraDetailsPolishTextTest
{
    [AvaloniaTheory]
    [InlineData("de", "Setzt Satzzeichen und Groß-/Kleinschreibung, behält deine Worte")]
    [InlineData("en", "Sets punctuation and capitalisation, keeps your words")]
    public async Task Einrichtung_Glaetten_ohne_Verweis_nach_unten(string language, string expected)
    {
        Loc.Instance.SetLanguage(language);
        try
        {
            using var scene = await UxWindowScenes.SetupAt(ThemeVariant.Light, SetupStep.Stage);
            Assert.Equal(expected, Description(ModesUiKit.Named<OptionGroup>(scene.Window, "StageBox"), "polish"));
        }
        finally
        {
            Loc.Instance.SetLanguage("de");
        }
    }

    [AvaloniaFact]
    public async Task Seite_Modi_Glaetten_ohne_Verweis_nach_unten()
    {
        Loc.Instance.SetLanguage("de");
        using var scene = await UxSettingsScenes.PageAsync("modes", ThemeVariant.Light, new UxSettingsScenes.PageSetup(() => ModesUiKit.Settings()));
        var group = ModesUiKit.Named<OptionGroup>(scene.Window, "StageBox");
        Assert.DoesNotContain("unten", Description(group, "polish"), StringComparison.Ordinal);
    }
}
