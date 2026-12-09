using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WhisperLoom.App.Services;
using WhisperLoom.App.Setup;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.Tests.Setup;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.Tour;

/// <summary>
/// Werkzeuge der Tour-Tests (WD-TOUR): Einrichtung bis zur Abschlussseite, Warten auf asynchrone Befehle, der gespeicherte Stand
/// „Tour gesehen“ frisch von der Platte und die Einstellungsdatei eines bestehenden Nutzers (ältere Version ohne das Feld).
/// Bilder der Bedienwege nur mit <c>WLD_SCREENSHOT_DIR</c> (wie <c>HelpButtonTest.Snap</c>).
/// </summary>
internal static class TourKit
{
    public static T Named<T>(Control root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    /// <summary>Echtes Einrichtungsfenster auf der Abschlussseite (Windows-Bedienung, Test-Key).</summary>
    public static async Task<SetupWindow> SetupAtDoneAsync(SetupFixture s)
    {
        s.Secrets.Values[SecretNames.Stt] = "test-key-not-real-71";
        await s.Settings.LoadKeysAsync();
        var window = new SetupWindow(s.Vm);
        window.Show();
        while (s.Vm.Current != SetupStep.Done)
        {
            s.Vm.Next();
        }
        ModesUiKit.Settle(window);
        return window;
    }

    /// <summary>Lässt die Oberfläche laufen, bis <paramref name="done"/> gilt (asynchrone Befehle wie „Fertig“).</summary>
    public static async Task UntilAsync(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }
        Dispatcher.UIThread.RunJobs();
        Assert.True(done(), "Zustand nicht erreicht");
    }

    /// <summary>„Tour gesehen“ aus der Datei im Datenordner, neu gelesen (nicht der Stand im Speicher).</summary>
    public static int SeenOnDisk(string dataDir) => SettingsStore.Desktop(new SettingsStore(dataDir).Load()).TourSeenVersion;

    public static void Snap(Window window, string way) => Help.HelpButtonTest.Snap(window, $"WD-TOUR-{way}.png");

    /// <summary>
    /// Einstellungsdatei, wie sie die Version vor der Tour schrieb: alle Felder, aber kein <c>desktop.tourSeenVersion</c>; dazu
    /// Felder, die diese Version nicht kennt (oberste Ebene, <c>desktop</c>, <c>android</c>) und eigene Werte des Nutzers.
    /// </summary>
    public static string OldSettingsJson()
    {
        var settings = new WhisperLoomSettings { Language = "en", Engine = "online" };
        settings.Refine.Stage = "beautify";
        settings.Refine.CustomModes.Add(new CustomMode { Id = "ticket", Name = "Ticket", Instruction = "Als Stichpunkte" });
        settings.History.Size = 50;
        var desktop = SettingsStore.Desktop(settings);
        desktop.HotkeyHold = "Ctrl+F9";
        desktop.StageFontSize = 40;
        desktop.UpdateChannel = "beta";
        SettingsStore.SetDesktop(settings, desktop);
        var root = JsonNode.Parse(SettingsJson.Serialize(settings))!.AsObject();
        var section = root[DesktopSettings.SectionName]!.AsObject();
        Assert.True(section.Remove("tourSeenVersion"), "Feld heißt desktop.tourSeenVersion");
        section["futureDesktop"] = new JsonObject { ["a"] = 1 };
        root["futureSection"] = new JsonObject { ["keep"] = "me" };
        root["android"] = new JsonObject { ["keyboardHeight"] = 42 };
        return root.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>Bestehender Nutzer: alte Datei im Datenordner, Einrichtung erledigt; der Controller arbeitet mit dem gelesenen Stand.</summary>
    public static (ControllerFixture Fixture, SetupState State) ExistingUser()
    {
        var f = new ControllerFixture(SettingsJson.Deserialize(OldSettingsJson()));
        File.WriteAllText(f.Store.FilePath, OldSettingsJson());
        var state = new SetupState(f.DataDir);
        state.MarkDone();
        return (f, state);
    }
}
