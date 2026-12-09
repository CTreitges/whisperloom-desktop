using Avalonia.Headless.XUnit;
using WhisperLoom.App.Services;
using WhisperLoom.App.ViewModels;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Tests.ReviewFix;

/// <summary>
/// X-10 (WD-FIXES, Frage F6 Default a): <c>desktop.tourSeenVersion</c> gilt nur für dieses Gerät. Vorher wanderte es mit
/// Export, Import, Sync und Provisioning — auf einem neuen Gerät mit übernommener Datei kam die Tour nie. Wege: Export und
/// Datei-Import der Seite „System“ (<see cref="SyncViewModel"/>, gespeicherte Datei neu gelesen) und das Provisioning
/// (<see cref="Provisioning.Plan"/>, auch Firmen-Sync über <c>ConfigApply</c>). Daten-Erhalt: übrige Desktop-Felder bleiben.
/// </summary>
public sealed class ReviewFixTourSeenLocalTest
{
    private static WhisperLoomSettings WithTour(int seen, string hold = "Ctrl+Win")
    {
        var settings = new WhisperLoomSettings();
        var desktop = SettingsStore.Desktop(settings);
        desktop.TourSeenVersion = seen;
        desktop.HotkeyHold = hold;
        SettingsStore.SetDesktop(settings, desktop);
        return settings;
    }

    [AvaloniaFact]
    public void X10_export_leaves_out_tour_seen_version_and_keeps_other_desktop_fields()
    {
        using var f = new ControllerFixture(WithTour(3, "Ctrl+Shift"));
        var sync = new SyncViewModel(f.Controller, new MemorySecretStore());

        var json = sync.ExportJson();

        Assert.DoesNotContain("tourSeenVersion", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"hotkeyHold\"", json, StringComparison.Ordinal); // übrige Desktop-Felder bleiben im Export
    }

    [AvaloniaTheory]
    [InlineData(0)]
    [InlineData(99)]
    public async Task X10_import_keeps_the_local_tour_seen_version(int fileValue)
    {
        using var f = new ControllerFixture(WithTour(3));
        var sync = new SyncViewModel(f.Controller, new MemorySecretStore());

        // Exakte Schreibweise: „TourSeenVersion“ weist die Grenze seit FIX-CASE-KEYS ab (FixCaseKeysImportTest).
        await sync.Preview($$$"""{"desktop":{"tourSeenVersion":{{{fileValue}}},"hotkeyHold":"Ctrl+Alt"},"history":{"size":250}}""");
        await sync.ApplyCommand.ExecuteAsync(null);

        var saved = f.Store.Load();
        Assert.Equal(3, SettingsStore.Desktop(saved).TourSeenVersion);
        Assert.Equal("Ctrl+Alt", SettingsStore.Desktop(saved).HotkeyHold); // übrige Felder der Datei gelten
        Assert.Equal(250, saved.History.Size);
        Assert.DoesNotContain(sync.Changes, c => c.Path.Contains("tourSeenVersion", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(99)]
    public void X10_provisioning_keeps_the_local_tour_seen_version(int fileValue)
    {
        var plan = Provisioning.Plan(WithTour(3), SyncDocument.Parse($$$"""{"desktop":{"tourSeenVersion":{{{fileValue}}}},"history":{"size":25}}"""));

        Assert.True(plan.CanApply, string.Join("; ", plan.Errors));
        Assert.Equal(3, SettingsStore.Desktop(plan.Settings!).TourSeenVersion);
        Assert.Equal(25, plan.Settings!.History.Size);
        Assert.Equal("Ctrl+Win", SettingsStore.Desktop(plan.Settings).HotkeyHold);
    }
}
