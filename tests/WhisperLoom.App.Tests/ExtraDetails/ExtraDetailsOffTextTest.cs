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
/// R-23 (EXTRA-DETAILS) im echten Einrichtungsfenster: „Aus“ sagt, dass keine KI läuft, die Bereinigung (Füllwörter,
/// Großschreibung) aber schon — nicht mehr „Rohtext, so wie erkannt“.
/// </summary>
public sealed class ExtraDetailsOffTextTest
{
    [AvaloniaTheory]
    [InlineData("de", "Keine KI, nur die Bereinigung")]
    [InlineData("en", "No AI, cleanup only")]
    public async Task Einrichtung_Modus_Aus_nennt_die_Bereinigung(string language, string expected)
    {
        Loc.Instance.SetLanguage(language);
        try
        {
            using var scene = await UxWindowScenes.SetupAt(ThemeVariant.Light, SetupStep.Stage);
            Assert.Equal(expected, Description(ModesUiKit.Named<OptionGroup>(scene.Window, "StageBox"), "off"));
        }
        finally
        {
            Loc.Instance.SetLanguage("de");
        }
    }
}
