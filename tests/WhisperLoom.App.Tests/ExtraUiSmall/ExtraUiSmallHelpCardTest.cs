using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using WhisperLoom.App.Design;
using WhisperLoom.App.Features.Selection;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Platform.Linux;
using WhisperLoom.App.Secrets;
using WhisperLoom.App.Tests.Features;
using WhisperLoom.App.Tests.Help;
using WhisperLoom.App.Services;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.Tests.Updates;
using WhisperLoom.App.ViewModels.Updates;
using WhisperLoom.App.Views.Help;
using WhisperLoom.App.Views.Updates;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Tests.ExtraUiSmall;

/// <summary>EXTRA-UI-SMALL U1: „Kurz erklärt“ unter Linux nennt die Befehle fürs Desktop-Kürzel statt der Windows-Tasten (echtes Hilfe-Fenster).</summary>
public sealed class ExtraUiSmallHelpCardTest
{
    private static List<string?> CardTexts(HelpWindow window)
    {
        ModesUiKit.Settle(window);
        var card = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "ShortCard");
        return [.. card.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text)];
    }

    [AvaloniaFact]
    public void U1_linux_card_shows_the_commands_not_the_windows_keys()
    {
        Loc.Instance.SetLanguage("de");
        var host = HelpHost.ForSettings(() => new WhisperLoomSettings(), windows: false);
        host.Open(HelpCatalog.Overview);
        var texts = CardTexts(host.Window!);

        Assert.Contains("WhisperLoom toggle", texts);
        Assert.Contains("WhisperLoom stage next", texts);
        Assert.Contains("WhisperLoom process-selection", texts);
        Assert.Contains(Loc.Instance["Extra_Short_WhereLinux"], texts);
        Assert.DoesNotContain(Loc.Instance["Help_Short_Hold"], texts); // Halten geht über Desktop-Kürzel nicht
        Assert.DoesNotContain(texts, t => t is not null && t.Contains("Overlay", StringComparison.Ordinal)); // Linux hat kein Overlay
        Assert.DoesNotContain(texts, t => t is not null && (t.Contains("Win", StringComparison.Ordinal) || t.Contains("Ctrl+", StringComparison.Ordinal)));
        HelpButtonTest.Snap(host.Window!, "EXTRA-UI-SMALL-U1.png");
        host.Window!.Close();
    }

    [AvaloniaTheory]
    [InlineData("de", "Strg+Win")]
    [InlineData("en", "Ctrl+Win")]
    public void U1_windows_card_keeps_the_set_keys(string language, string holdKeys)
    {
        // Tastennamen folgen der Oberflächensprache (#76, KeyNames): Erwartung aus derselben Quelle, nicht fest „Ctrl+Win“.
        var before = Loc.Instance.Language;
        Loc.Instance.SetLanguage(language);
        try
        {
            var host = HelpHost.ForSettings(() => new WhisperLoomSettings(), windows: true);
            host.Open(HelpCatalog.Overview);
            var texts = CardTexts(host.Window!);

            Assert.Equal(holdKeys, KeyNames.Display("Ctrl+Win"));
            Assert.Contains(KeyNames.Display("Ctrl+Win"), texts);
            Assert.Contains(Loc.Instance["Help_Short_Hold"], texts);
            Assert.Contains(Loc.Instance["Help_Short_Where"], texts);
            Assert.DoesNotContain("WhisperLoom toggle", texts);
            host.Window!.Close();
        }
        finally
        {
            Loc.Instance.SetLanguage(before); // andere Tests erwarten ihre Sprache
        }
    }
}
