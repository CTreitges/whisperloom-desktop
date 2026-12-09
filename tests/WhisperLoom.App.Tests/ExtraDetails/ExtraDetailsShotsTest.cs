using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using WhisperLoom.App.Design;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Setup;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.Tests.Ux;
using WhisperLoom.App.Views;

namespace WhisperLoom.App.Tests.ExtraDetails;

/// <summary>
/// Bilder vorher/nachher der EXTRA-DETAILS-Befunde aus denselben Szenen: nur mit <c>WLD_X_SHOTS_DIR</c> (sonst übersprungen).
/// Derselbe Test läuft auf dem Basis-Commit (vorher) und auf dem Branch (nachher); Dateiname = Szene.
/// </summary>
public sealed class ExtraDetailsShotsTest
{
    private static async Task<UxScene> Scene(string id) => id switch
    {
        "R-8-suche" => await UxSettingsScenes.PageAsync("dictation", ThemeVariant.Light, new UxSettingsScenes.PageSetup(Act: w =>
        {
            ModesUiKit.Type(w, w.FindControl<TextBox>("SearchBox")!, "Taste");
            return Task.CompletedTask;
        })),
        "R-22-einrichtung" => await UxWindowScenes.SetupAt(ThemeVariant.Light, SetupStep.Hotkey),
        "R-22-einstellungen" => await UxSettingsScenes.PageAsync("dictation", ThemeVariant.Light),
        "R-23-24-einrichtung" => await UxWindowScenes.SetupAt(ThemeVariant.Light, SetupStep.Stage),
        "R-25-fokus-option" => await Focused(await UxWindowScenes.SetupAt(ThemeVariant.Light, SetupStep.Recognition), "EngineBox"),
        "R-25-fokus-rueckgaengig" => await FocusedUndo(),
        "R-25-verlauf" => await UxWindowScenes.History(ThemeVariant.Light, empty: false),
        "R-25-pfeile" => await UxSettingsScenes.PageAsync("output", ThemeVariant.Light, new UxSettingsScenes.PageSetup(UxSettingsScenes.WithProfiles)),
        "R-26-einrichtung" => await UxWindowScenes.SetupAt(ThemeVariant.Light, SetupStep.Language),
        "R-26-erkennung" => await UxSettingsScenes.PageAsync("recognition", ThemeVariant.Light),
        "R-28-firma" => await UxSettingsScenes.PageAsync("company", ThemeVariant.Light, new UxSettingsScenes.PageSetup(Company: true, Joined: true)),
        _ => throw new ArgumentOutOfRangeException(nameof(id), id),
    };

    private static Task<UxScene> Focused(UxScene scene, string group)
    {
        ModesUiKit.Named<OptionGroup>(scene.Window, group).Buttons.First(b => b.IsChecked == true).Focus(NavigationMethod.Tab);
        return Task.FromResult(scene);
    }

    private static async Task<UxScene> FocusedUndo()
    {
        var scene = await UxSettingsScenes.PageAsync("output", ThemeVariant.Light, new UxSettingsScenes.PageSetup(UxSettingsScenes.WithProfiles, Act: w =>
        {
            w.Settings!.Profiles.Rows[1].DeleteCommand.Execute(null);
            return Task.CompletedTask;
        }));
        ModesUiKit.Settle(scene.Window);
        var undo = ModesUiKit.Named<Button>(scene.Window, "UndoButton");
        undo.BringIntoView();
        undo.Focus(NavigationMethod.Tab);
        return scene;
    }

    [AvaloniaFact]
    public async Task Bilder_der_Befunde()
    {
        var dir = Environment.GetEnvironmentVariable("WLD_X_SHOTS_DIR");
        if (dir is null)
        {
            Assert.Skip("WLD_X_SHOTS_DIR nicht gesetzt");
            return;
        }
        Directory.CreateDirectory(dir);
        Loc.Instance.SetLanguage("de");
        string[] ids = ["R-8-suche", "R-22-einrichtung", "R-22-einstellungen", "R-23-24-einrichtung", "R-25-fokus-option", "R-25-fokus-rueckgaengig",
            "R-25-verlauf", "R-25-pfeile", "R-26-einrichtung", "R-26-erkennung", "R-28-firma"];
        foreach (var id in ids)
        {
            using var scene = await Scene(id);
            ModesUiKit.Settle(scene.Window);
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            var frame = scene.Window.CaptureRenderedFrame() ?? throw new InvalidOperationException(id);
            frame.Save(Path.Combine(dir, id + ".png"), PngBitmapEncoderOptions.Default);
        }
    }
}
