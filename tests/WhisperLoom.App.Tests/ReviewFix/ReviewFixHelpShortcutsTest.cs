using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;
using WhisperLoom.App.Tests.Help;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.Views.Help;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.ReviewFix;

/// <summary>
/// X-6 (WD-FIXES): „Kurz erklärt“ war ein Schnappschuss beim ersten Öffnen; nach einer Änderung des Tastenkürzels zeigte die
/// offene Hilfe die alten. Weg wie die App: <see cref="HelpHost"/> über <see cref="HelpHost.ForSettings"/>, „Hilfe“ erneut
/// geöffnet bzw. Fenster aktiviert, Karte im echten Fenster gelesen.
/// </summary>
public sealed class ReviewFixHelpShortcutsTest
{
    // Windows-Karte (eingestellte Tasten); die Linux-Karte prüft ExtraUiSmallTest (U1).
    private static HelpHost Host(WhisperLoomSettings settings) => HelpHost.ForSettings(() => settings, windows: true);

    private static List<string?> CardTexts(HelpWindow window)
    {
        ModesUiKit.Settle(window);
        var card = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "ShortCard");
        return [.. card.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text)];
    }

    private static void SetToggle(WhisperLoomSettings settings, string combo)
    {
        var desktop = SettingsStore.Desktop(settings);
        desktop.HotkeyToggle = combo;
        SettingsStore.SetDesktop(settings, desktop);
    }

    [AvaloniaFact]
    public void X6_open_help_shows_the_new_shortcut_after_a_change()
    {
        Loc.Instance.SetLanguage("de");
        var settings = new WhisperLoomSettings();
        var host = Host(settings);
        host.Open(HelpCatalog.Overview);
        Assert.Contains("Strg+Leertaste", CardTexts(host.Window!)); // R-22: deutsche Tastenkappen

        SetToggle(settings, "Ctrl+Alt+T");
        host.Open(HelpCatalog.Overview); // „Hilfe“ erneut gedrückt, Fenster noch offen

        var texts = CardTexts(host.Window!);
        Assert.Contains("Strg+Alt+T", texts);
        Assert.DoesNotContain("Strg+Leertaste", texts);
        HelpButtonTest.Snap(host.Window!, "WD-FIXES-X-6.png");
        host.Window!.Close();
    }

    [AvaloniaFact]
    public void X6_reopened_and_activated_help_reads_the_shortcuts_again()
    {
        Loc.Instance.SetLanguage("de");
        var settings = new WhisperLoomSettings();
        var host = Host(settings);
        host.Open(HelpCatalog.Overview);
        host.Window!.Close();

        SetToggle(settings, "Ctrl+Alt+R");
        host.Open(HelpCatalog.Overview);
        Assert.Contains("Strg+Alt+R", CardTexts(host.Window!));

        SetToggle(settings, "Ctrl+Alt+U");
        host.Window!.Activate();
        Assert.Contains("Strg+Alt+U", CardTexts(host.Window!));
        host.Window!.Close();
    }
}
