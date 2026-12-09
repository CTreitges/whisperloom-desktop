using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Setup;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.Tests.Ux;
using WhisperLoom.App.Views;
using static WhisperLoom.App.Tests.ExtraDetails.ExtraDetailsKit;

namespace WhisperLoom.App.Tests.ExtraDetails;

/// <summary>
/// R-26 (EXTRA-DETAILS) in den echten Fenstern: „Sprache beim Diktieren“ zeigt „Deutsch“ statt „DE“; die Empfehlung sagt
/// „empfohlen“ nur einmal („Empfehlung: GPT Transcribe“).
/// </summary>
public sealed class ExtraDetailsWordingTest
{
    [AvaloniaFact]
    public async Task Einrichtung_Sprache_beim_Diktieren_ausgeschrieben()
    {
        Loc.Instance.SetLanguage("de");
        using var scene = await UxWindowScenes.SetupAt(ThemeVariant.Light, SetupStep.Language);
        var texts = Texts(ModesUiKit.Named<ComboBox>(scene.Window, "LanguageBox"));
        Assert.Contains("Deutsch", texts);
        Assert.DoesNotContain("DE", texts);
    }

    [AvaloniaFact]
    public async Task Erkennung_Sprache_ausgeschrieben_und_empfohlen_nur_einmal()
    {
        Loc.Instance.SetLanguage("de");
        using var scene = await UxSettingsScenes.PageAsync("recognition", ThemeVariant.Light);
        var w = (SettingsWindow)scene.Window;
        var recommended = Assert.Single(Texts(ModesUiKit.Named<Control>(w, "SttModelPicker")), t => t.StartsWith("Empfehlung:", StringComparison.Ordinal));
        Assert.Equal("Empfehlung: GPT Transcribe", recommended);
        Assert.Contains("Deutsch", Texts(ModesUiKit.Named<ComboBox>(w, "LanguageBox")));
    }
}
