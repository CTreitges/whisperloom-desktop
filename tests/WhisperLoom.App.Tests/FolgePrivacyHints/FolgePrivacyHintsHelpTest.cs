using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Tests.Help;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.Views.Help;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.FolgePrivacyHints;

/// <summary>FOLGE-PRIVACY-HINTS P2: Satz zum Win+V-Verlauf und Cloud-Abgleich in der Hilfe „Datenschutz“ (echtes Hilfe-Fenster).</summary>
public sealed class FolgePrivacyHintsHelpTest
{
    [AvaloniaTheory]
    [InlineData("de")]
    [InlineData("en")]
    public void P2_privacy_help_mentions_the_win_v_history_and_cloud_sync(string language)
    {
        var before = Loc.Instance.Language;
        Loc.Instance.SetLanguage(language);
        try
        {
            var host = HelpHost.ForSettings(() => new WhisperLoomSettings(), windows: true);
            host.Open("privacy");
            var window = host.Window!;
            ModesUiKit.Settle(window);
            var texts = window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "").ToList();

            var line = Assert.Single(texts, t => t.Contains("Win+V", StringComparison.Ordinal));
            Assert.Equal(Loc.Instance["Folge_Help_privacy_Clipboard"].TrimStart('•', ' '), line);
            Assert.Contains(language == "de" ? "Cloud" : "cloud", line, StringComparison.Ordinal);
            if (language == "de")
            {
                HelpButtonTest.Snap(window, "FOLGE-PRIVACY-HINTS-P2.png");
            }
            window.Close();
        }
        finally
        {
            Loc.Instance.SetLanguage(before); // andere Tests erwarten ihre Sprache
        }
    }
}
