using Avalonia.Headless.XUnit;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;
using WhisperLoom.App.ViewModels;
using WhisperLoom.App.Views.Help;
using WhisperLoom.App.Views.Tour;
using WhisperLoom.Core.Contracts.Settings;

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

    [AvaloniaTheory]
    [InlineData("Enter", "Enter", "Enter")]
    [InlineData("Backspace", "Rücktaste", "Backspace")]
    [InlineData("Esc", "Esc", "Esc")]
    [InlineData("Tab", "Tab", "Tab")]
    [InlineData("Pause", "Pause", "Pause")]
    [InlineData("Insert", "Einfg", "Insert")]
    [InlineData("Home", "Pos1", "Home")]
    [InlineData("End", "Ende", "End")]
    [InlineData("PageUp", "Bild auf", "Page Up")]
    [InlineData("PageDown", "Bild ab", "Page Down")]
    [InlineData("Left", "Pfeil links", "Left arrow")]
    [InlineData("Up", "Pfeil oben", "Up arrow")]
    [InlineData("Right", "Pfeil rechts", "Right arrow")]
    [InlineData("Down", "Pfeil unten", "Down arrow")]
    [InlineData("CapsLock", "Feststelltaste", "Caps Lock")]
    [InlineData("ScrollLock", "Rollen", "Scroll Lock")]
    [InlineData("PrintScreen", "Druck", "Print Screen")]
    [InlineData("Apps", "Menütaste", "Menu key")]
    public void Jede_benannte_Taste_heisst_wie_die_Oberflaeche(string key, string german, string english)
    {
        try
        {
            Loc.Instance.SetLanguage("de");
            Assert.Equal("Strg+Alt+" + german, KeyNames.Display("Ctrl+Alt+" + key));
            Loc.Instance.SetLanguage("en");
            Assert.Equal("Ctrl+Alt+" + english, KeyNames.Display("Ctrl+Alt+" + key));
        }
        finally
        {
            Loc.Instance.SetLanguage("de");
        }
    }

    [AvaloniaTheory]
    [InlineData("")]
    [InlineData("  ")]
    public void Leeres_Kuerzel_heisst_in_Tour_und_Hilfe_ausgeschaltet(string combo)
    {
        Loc.Instance.SetLanguage("de");
        var shortcuts = new HelpShortcuts(combo, combo, combo, combo);
        using var tour = new TourViewModel(shortcuts: shortcuts, windows: true);
        tour.Index = tour.StepItems.ToList().FindIndex(s => Loc.Instance[s.Step.TextKey].Contains("{3}"));
        Assert.Contains(Loc.Instance["Tour_KeyOff"], tour.Text);
        Assert.All(shortcuts.Rows, r => Assert.Equal(Loc.Instance["Help_Short_Off"], r.KeysText));
        Assert.All(shortcuts.Rows, r => Assert.True(r.IsOff));
        // Der Schalter in den Einstellungen sagt dasselbe („Markierung verarbeiten“ ist einzeln abschaltbar).
        Assert.False(new HotkeysViewModel(new DesktopSettings(), null, new SelectionSettings { HotkeyCombo = combo }).SelectionOn);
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
