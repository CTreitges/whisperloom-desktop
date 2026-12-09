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

/// <summary>EXTRA-UI-SMALL U3: Die Versionsliste hat den Knopf „Hilfe“ wie die übrigen Ansichten (echtes Fenster, Klick).</summary>
public sealed class ExtraUiSmallVersionListTest
{
    [AvaloniaFact]
    public async Task U3_version_list_has_the_help_button_and_opens_the_help()
    {
        Loc.Instance.SetLanguage("de");
        var previous = HelpLauncher.Handler;
        var opened = new List<string>();
        HelpLauncher.Handler = opened.Add;
        var dir = Path.Combine(Path.GetTempPath(), "wl-extra-ui-" + Guid.NewGuid().ToString("N"));
        try
        {
            var client = new FakeUpdateClient { CurrentVersion = "1.0.1" };
            client.Feeds[FakeUpdateClient.Stable] = ["1.0.0", "1.0.1"];
            client.Feeds[FakeUpdateClient.Beta] = ["1.1.0-beta.1"];
            var vm = new VersionListViewModel(client, new AppLog(dir), () => PolicySettings.None, (_, _) => Task.FromResult(false));
            await vm.LoadAsync();
            var window = new VersionListWindow(vm) { Width = 620, Height = 480 };
            window.Show();
            ModesUiKit.Settle(window);
            var button = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "HelpButton");
            Assert.True(button.IsEffectivelyVisible);
            Assert.Equal(Loc.Instance["Extra_VersionList_HelpName"], Avalonia.Automation.AutomationProperties.GetName(button));
            Assert.Contains(Loc.Instance["Help_Button"], button.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
            HelpButtonTest.Snap(window, "EXTRA-UI-SMALL-U3.png");

            ModesUiKit.Click(window, button);
            Assert.Equal([HelpCatalog.TopicForPage("system")], opened);
            window.Close();
        }
        finally
        {
            HelpLauncher.Handler = previous;
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
