using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WhisperLoom.App.Design;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.Tests.Settings;
using WhisperLoom.App.ViewModels;
using WhisperLoom.App.ViewModels.Settings;
using WhisperLoom.App.Views;

namespace WhisperLoom.App.Tests.MenuStructure;

/// <summary>
/// Helfer der WD-MENU-Tests: Einstellungsfenster öffnen, Seite per Klick in der echten Seitenleiste wählen, Zeilen der
/// gezeigten Seite lesen und Bilder der Bedienwege (nur mit <c>WLD_MENU_SHOTS_DIR</c>, Datei <c>WD-MENU-&lt;weg&gt;.png</c>,
/// längste Kante ≤ 1200 px).
/// </summary>
// Doku: Avalonia.Headless HeadlessWindowExtensions (MouseDown/MouseUp/CaptureRenderedFrame), Muster wie ModesUiKit (abgerufen 2026-12-09).
internal static class MenuStructureKit
{
    public static SettingsWindow Open(ControllerFixture f, int width = 980, int height = 900)
    {
        SettingsShellViewModel.LastPage = "dictation";
        var window = new SettingsWindow(new SettingsViewModel(f.Controller, new MemorySecretStore(), new FakeAccessChecker())) { Width = width, Height = height };
        window.Show();
        ModesUiKit.Settle(window);
        return window;
    }

    /// <summary>Klick auf den Eintrag der Seite in der Seitenleiste; danach ist die Seite gezeigt.</summary>
    public static SettingsPage ClickSidebar(SettingsWindow window, string pageId)
    {
        var list = window.FindControl<ListBox>("PageList")!;
        var item = (Control)list.ContainerFromItem(window.Shell!.Page(pageId))!;
        ModesUiKit.Click(window, item);
        Assert.Equal(pageId, window.Shell.SelectedPage!.Id);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        return window.FindControl<ContentControl>("PageHost")!.GetVisualDescendants().OfType<SettingsPage>().First();
    }

    /// <summary>Pfade der Zeilen auf der gezeigten Seite mit dem Titel ihrer Gruppe (auch in zugeklappten Bereichen).</summary>
    public static List<(string Path, string? Group)> RowsWithGroup(SettingsWindow window) =>
        [.. SettingsUi.Rows(window).Where(r => r.Path is not null).Select(r => (r.Path!, r.FindLogicalAncestorOfType<SettingsGroup>()?.TitleKey))];

    public static T Named<T>(SettingsWindow window, string name) where T : Control => SettingsUi.Named<T>(window, name);

    /// <summary>Optionsfeld mit diesem Wert in einer <see cref="OptionGroup"/> anklicken.</summary>
    public static void ClickOption(SettingsWindow window, OptionGroup group, string value)
    {
        var button = group.Buttons.Single(b => b.DataContext is Choice c && c.Value == value);
        ModesUiKit.Click(window, button);
    }

    public static void Shot(Window window, string way)
    {
        var dir = Environment.GetEnvironmentVariable("WLD_MENU_SHOTS_DIR");
        if (string.IsNullOrEmpty(dir))
        {
            return;
        }
        ModesUiKit.Settle(window);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(30);
        Dispatcher.UIThread.RunJobs();
        var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("kein Frame");
        Assert.True(Math.Max(frame.PixelSize.Width, frame.PixelSize.Height) <= 1200, $"Bild {frame.PixelSize}");
        Directory.CreateDirectory(dir);
        frame.Save(Path.Combine(dir, $"WD-MENU-{way}.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    }
}
