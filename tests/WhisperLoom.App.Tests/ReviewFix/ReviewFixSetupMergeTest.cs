using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;
using WhisperLoom.App.Setup;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.Tests.Setup;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.ReviewFix;

/// <summary>
/// X-8 (WD-FIXES): Die Einrichtung speicherte bei „Fertig“ und „Später fortsetzen“ ihre ganze Kopie der Einstellungen; was
/// sich währenddessen an anderer Stelle änderte (Einstellungsfenster, Tray, Import), ging verloren. Jetzt nur die geänderten
/// Pfade wie das Einstellungsfenster. Weg: echtes Einrichtungsfenster, Änderung von außen über den Controller, „Fertig“
/// geklickt bzw. „Später fortsetzen“, gespeicherte Datei neu gelesen.
/// </summary>
public sealed class ReviewFixSetupMergeTest
{
    private static async Task ChangeOutsideAsync(SetupFixture s)
    {
        var copy = SettingsMerge.FromJson(SettingsMerge.ToJson(s.F.Controller.Settings));
        copy.History.Size = 250;
        copy.Selection.HotkeyCombo = "Ctrl+Alt+Q";
        var desktop = SettingsStore.Desktop(copy);
        desktop.TourSeenVersion = 9;
        SettingsStore.SetDesktop(copy, desktop);
        await s.F.Controller.ApplySettingsAsync(copy);
    }

    private static void AssertBoth(WhisperLoomSettings saved)
    {
        Assert.Equal("en", saved.Language); // Wahl im Assistenten
        Assert.Equal(250, saved.History.Size); // von außen geändert
        Assert.Equal("Ctrl+Alt+Q", saved.Selection.HotkeyCombo);
        Assert.Equal(9, SettingsStore.Desktop(saved).TourSeenVersion);
    }

    [AvaloniaFact]
    public async Task X8_finish_keeps_values_changed_elsewhere_during_setup()
    {
        Loc.Instance.SetLanguage("de");
        using var s = new SetupFixture();
        var window = new SetupWindow(s.Vm);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        s.Settings.Language = s.Settings.Languages.Single(l => l.Value == "en");

        await ChangeOutsideAsync(s);
        for (var i = 0; i < 12 && !s.Vm.IsLast; i++)
        {
            ModesUiKit.Click(window, window.FindControl<Button>("NextButton")!);
            Dispatcher.UIThread.RunJobs();
        }
        ModesUiKit.Click(window, window.FindControl<Button>("FinishButton")!);
        for (var i = 0; i < 50 && s.Closed == 0; i++)
        {
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();
        }

        Assert.Equal(1, s.Closed);
        AssertBoth(s.F.Store.Load());
        AssertBoth(s.F.Controller.Settings);
    }

    [AvaloniaFact]
    public async Task X8_resume_later_keeps_values_changed_elsewhere_during_setup()
    {
        Loc.Instance.SetLanguage("de");
        using var s = new SetupFixture();
        s.Settings.Language = s.Settings.Languages.Single(l => l.Value == "en");

        await ChangeOutsideAsync(s);
        await s.Vm.LaterCommand.ExecuteAsync(null);

        Assert.False(s.State.Done);
        AssertBoth(s.F.Store.Load());
    }
}
