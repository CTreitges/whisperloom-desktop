using Avalonia.Headless.XUnit;
using WhisperLoom.App.Localization;
using WhisperLoom.App.ViewModels;

namespace WhisperLoom.App.Tests.ExtraDetails;

/// <summary>
/// R-22/R-26 (EXTRA-DETAILS): die eine Stelle für Tastennamen und der Name der Erkennungssprache, Randfälle. Die Wirkung im
/// Fenster prüfen <see cref="ExtraDetailsKeyNamesTest"/> und <see cref="ExtraDetailsWordingTest"/>.
/// </summary>
public sealed class ExtraDetailsKeyNamesUnitTest
{
    [AvaloniaTheory]
    [InlineData("de", "Ctrl+Alt+Shift+S", "Strg+Alt+Umschalt+S")]
    [InlineData("de", "Ctrl+Delete", "Strg+Entf")]
    [InlineData("de", "Win+Space", "Win+Leertaste")]
    [InlineData("de", "strg+space", "Strg+Leertaste")]
    [InlineData("en", "Ctrl+Alt+Shift+S", "Ctrl+Alt+Shift+S")]
    [InlineData("en", "Ctrl+Delete", "Ctrl+Del")]
    [InlineData("en", "Ctrl+Space", "Ctrl+Space")]
    [InlineData("de", "F9", "F9")]
    [InlineData("de", "", "")]
    [InlineData("de", "Kaputt+Unsinn", "Kaputt+Unsinn")]
    public void Display_in_der_Sprache_der_Oberflaeche(string language, string combo, string expected)
    {
        Loc.Instance.SetLanguage(language);
        try
        {
            Assert.Equal(expected, KeyNames.Display(combo));
        }
        finally
        {
            Loc.Instance.SetLanguage("de");
        }
    }

    [AvaloniaFact]
    public void Display_null_ist_leer() => Assert.Equal("", KeyNames.Display(null));

    [AvaloniaTheory]
    [InlineData("GPT Transcribe (empfohlen)", "GPT Transcribe")]
    [InlineData("Model X (recommended)", "Model X")]
    [InlineData("Whisper Large", "Whisper Large")]
    [InlineData("(empfohlen)", "(empfohlen)")]
    public void Empfehlung_ohne_doppeltes_empfohlen(string label, string expected) =>
        Assert.Equal(expected, ViewModels.Settings.SettingsPageViewModel.WithoutRecommendedMark(label));

    [AvaloniaTheory]
    [InlineData("de", "fr", "Französisch")]
    [InlineData("en", "fr", "French")]
    [InlineData("de", "xx", "XX")]
    public void Sprache_ausgeschrieben_unbekannter_Code_bleibt(string language, string code, string expected)
    {
        Loc.Instance.SetLanguage(language);
        try
        {
            Assert.Equal(expected, SettingsViewModel.LanguageLabel(code));
        }
        finally
        {
            Loc.Instance.SetLanguage("de");
        }
    }
}
