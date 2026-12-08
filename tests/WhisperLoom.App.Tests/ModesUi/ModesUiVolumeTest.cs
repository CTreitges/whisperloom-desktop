using System.Globalization;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Tests.Settings;
using WhisperLoom.App.ViewModels;
using WhisperLoom.App.ViewModels.Settings;
using WhisperLoom.App.Views;

namespace WhisperLoom.App.Tests.ModesUi;

/// <summary>
/// WD-MODES-UI Mengentest (PFLICHT:mengentest): 60 eigene Modi. Die Liste der Seite „Modi“ rollt, Bearbeiten und Sortieren
/// gehen auch am Ende, jede Platz-Auswahl zeigt alle, „Eigene“ erreicht durch Tippen alle 60 und kehrt zum ersten zurück, die
/// Liste hinter „Eigene“ filtert. Zeiten je Schritt gehen in <c>WLD_MODES_TIMES_FILE</c> (Log des Laufs).
/// </summary>
public sealed class ModesUiVolumeTest
{
    private const int Count = 60;

    private static void Report(string step, TimeSpan elapsed)
    {
        var line = string.Create(CultureInfo.InvariantCulture, $"ModesUiVolume {step}: {elapsed.TotalMilliseconds:F0} ms");
        TestContext.Current.SendDiagnosticMessage(line);
        if (Environment.GetEnvironmentVariable("WLD_MODES_TIMES_FILE") is { Length: > 0 } file)
        {
            File.AppendAllText(file, line + Environment.NewLine);
        }
        Assert.True(elapsed < TimeSpan.FromSeconds(20), line);
    }

    [AvaloniaFact]
    public async Task Sixty_modes_stay_usable_on_the_modes_page()
    {
        Loc.Instance.SetLanguage("de");
        using var f = new ControllerFixture(ModesUiKit.Settings(customs: Count));
        var window = new SettingsWindow(new SettingsViewModel(f.Controller, new MemorySecretStore(), new FakeAccessChecker())) { Width = 900, Height = 1000 };
        window.Show();
        Report("seite-oeffnen", ModesUiKit.Time(() => SettingsUi.Show(window, "modes")));

        var list = ModesUiKit.Named<ItemsControl>(window, "ModeList");
        Assert.Equal(Count, list.ItemCount);
        var scroll = ModesUiKit.Named<ScrollViewer>(window, "ModeScroll");
        Assert.True(scroll.Extent.Height > scroll.Viewport.Height, "Liste rollt nicht");

        Button Row(string name, string text) => list.GetVisualDescendants().OfType<Button>()
            .First(b => b.DataContext is CustomModeRow r && r.Name == name && (b.Content as string) == text);
        Report("sortieren-am-ende", ModesUiKit.Time(() => ModesUiKit.Click(window, Row("Modus 60", "↑"))));
        await window.Settings!.Pending;
        Assert.Equal(["m60", "m59"], f.Store.Load().Refine.CustomModes.Skip(Count - 2).Select(m => m.Id));
        Assert.True(scroll.Offset.Y > 0, "nicht ans Ende gerollt");

        Report("bearbeiten-am-ende", ModesUiKit.Time(() =>
        {
            ModesUiKit.Click(window, Row("Modus 59", "Bearbeiten"));
            ModesUiKit.Type(window, ModesUiKit.Named<TextBox>(window, "NameBox"), "Letzter");
            ModesUiKit.Click(window, ModesUiKit.Named<Button>(window, "ApplyModeButton"));
        }));
        await window.Settings!.Pending;
        Assert.Equal("Letzter", f.Store.Load().Refine.CustomModes[^1].Name);

        var slots = ModesUiKit.Named<ItemsControl>(window, "SlotList").GetVisualDescendants().OfType<ComboBox>().ToList();
        Assert.All(slots, s => Assert.Equal(5 + Count, s.ItemCount));
        window.Close();
    }

    [AvaloniaFact]
    public void Tapping_custom_reaches_all_sixty_and_returns_to_the_first()
    {
        Loc.Instance.SetLanguage("de");
        using var f = new ControllerFixture(ModesUiKit.Settings(customs: Count));
        var window = new StageWindow(new StageViewModel(f.Controller)) { Width = 1000, Height = 900 };
        window.Show();
        ModesUiKit.Settle(window);
        ModesUiKit.Click(window, ModesUiKit.Named<Button>(window, "StageButton"));
        var seen = new List<string>();
        Report("durchschalten-61", ModesUiKit.Time(() =>
        {
            for (var i = 0; i <= Count; i++)
            {
                ModesUiKit.Click(window, ModesUiKit.Option(window, "custom"));
                seen.Add(f.Controller.Settings.Refine.CustomActive);
            }
        }));
        Assert.Equal([.. Enumerable.Range(1, Count).Select(i => $"m{i}"), "m1"], seen);
        Assert.Equal("m1", f.Store.Load().Refine.CustomActive);

        ModesUiKit.Click(window, ModesUiKit.Option(window, "custom"), MouseButton.Right);
        var vm = (Design.StagePickerViewModel)ModesUiKit.Named<Design.StagePicker>(window, "StagePickerView").DataContext!;
        Assert.Equal(Count, vm.OwnModes.Count);
        Assert.True(ModesUiKit.Named<ScrollViewer>(window, "OwnScroll").Extent.Height > 240, "Liste hinter „Eigene“ rollt nicht");
        Report("filtern", ModesUiKit.Time(() => ModesUiKit.Type(window, ModesUiKit.Named<TextBox>(window, "OwnFilterBox"), "Modus 5")));
        Assert.Equal(11, vm.OwnModes.Count); // „Modus 5“ und „Modus 50“ bis „Modus 59“
        ModesUiKit.Click(window, ModesUiKit.Option(window, "custom:m57"));
        Assert.Equal("m57", f.Store.Load().Refine.CustomActive);
        window.Close();
    }
}
