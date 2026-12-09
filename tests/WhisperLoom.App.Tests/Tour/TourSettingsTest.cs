using System.Text.Json.Nodes;
using WhisperLoom.App.Services;
using WhisperLoom.App.Views.Tour;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.Tour;

/// <summary>
/// WD-TOUR, Datenerhalt: „Tour gesehen“ ist ein zusätzliches Feld (<c>desktop.tourSeenVersion</c>). Eine Datei der Version davor
/// liest weiter (gilt als nie gesehen), und das Speichern ändert an ihr nur dieses eine Feld – eigene Werte und Felder, die
/// diese Version nicht kennt, bleiben.
/// </summary>
public sealed class TourSettingsTest
{
    [Fact]
    public async Task Tour_seen_is_the_only_change_to_an_existing_settings_file()
    {
        // Vorbestand auf der Platte, gelesen über den echten Ladeweg; der Controller speichert über den echten Schreibweg.
        var before = TourKit.OldSettingsJson();
        using var old = new ControllerFixture();
        File.WriteAllText(old.Store.FilePath, before);
        using var f = new ControllerFixture(old.Store.Load());
        var host = new TourHost(f.Controller);
        Assert.Equal(0, host.SeenVersion);

        await host.MarkSeenAsync();

        var after = JsonNode.Parse(File.ReadAllText(f.Store.FilePath))!.AsObject();
        var desktop = after[DesktopSettings.SectionName]!.AsObject();
        Assert.Equal(TourCatalog.Version, desktop["tourSeenVersion"]!.GetValue<int>());
        // Felder, die diese Version nicht kennt, und eigene Werte sind noch da …
        Assert.Equal(1, desktop["futureDesktop"]!["a"]!.GetValue<int>());
        Assert.Equal("me", after["futureSection"]!["keep"]!.GetValue<string>());
        Assert.Equal(42, after["android"]!["keyboardHeight"]!.GetValue<int>());
        Assert.Equal("Ctrl+F9", desktop["hotkeyHold"]!.GetValue<string>());
        Assert.Equal("ticket", after["refine"]!["customModes"]![0]!["id"]!.GetValue<string>());
        // … und ohne das neue Feld ist die Datei dieselbe wie vorher.
        desktop.Remove("tourSeenVersion");
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(before), after), "Datei außer desktop.tourSeenVersion verändert");
    }

    [Fact]
    public void Tour_seen_missing_or_partial_desktop_section_reads_as_never_seen()
    {
        // Ganz alte bzw. von Hand gekürzte Datei: kein Abschnitt desktop bzw. nur ein Feld darin.
        Assert.Equal(0, SettingsStore.Desktop(SettingsJson.Deserialize("""{"schemaVersion":1,"language":"de"}""")).TourSeenVersion);
        var partial = SettingsJson.Deserialize("""{"schemaVersion":1,"desktop":{"hotkeyHold":"Ctrl+F9","tourSeenVersion":1}}""");
        Assert.Equal(1, SettingsStore.Desktop(partial).TourSeenVersion);
        Assert.Equal("Ctrl+F9", SettingsStore.Desktop(partial).HotkeyHold);
    }
}
