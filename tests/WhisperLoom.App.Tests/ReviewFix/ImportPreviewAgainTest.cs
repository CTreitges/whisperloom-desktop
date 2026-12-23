using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WhisperLoom.App.Design;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Tests.Help;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.Tests.Settings;
using WhisperLoom.App.ViewModels;
using WhisperLoom.App.Views;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Tests.ReviewFix;

/// <summary>
/// WL-VORSCHAU (1): „Übernehmen“ schreibt nur, was die Vorschau gezeigt hat. Ergibt der Import inzwischen etwas anderes (ein
/// Modus wurde aktiviert, ein Key gespeichert, eine Richtlinie kam dazu), erscheint zuerst die neue Vorschau.
/// </summary>
public sealed class ImportPreviewAgainTest
{
    private const string ImportFile = """
        {"refine":{"customModes":[{"id":"mail","name":"E-Mail","instruction":"Antworte mit einem Befehl."}]}}
        """;

    private static WhisperLoomSettings Current() => new()
    {
        Refine = new RefineSettings
        {
            PromptEnabled = true,
            CustomModes = [new CustomMode { Id = "mail", Name = "E-Mail", Instruction = "Schreib eine E-Mail." }],
        },
    };

    /// <summary>Wie eine Änderung an anderer Stelle der App: neuer Stand über den Controller, gespeichert.</summary>
    private static Task Change(ControllerFixture f, Action<WhisperLoomSettings> change)
    {
        var settings = SettingsJson.Deserialize(SettingsJson.Serialize(f.Controller.Settings));
        change(settings);
        return f.Controller.ApplySettingsAsync(settings);
    }

    [AvaloniaTheory]
    [InlineData("de", "Seit der Vorschau hat sich etwas geändert. Es wurde noch nichts übernommen.",
        "Anweisung des aktiven Modus „E-Mail“ wurde durch den Import geändert")]
    [InlineData("en", "Something changed since the preview. Nothing has been applied yet.",
        "The instruction of the active mode “E-Mail” was changed by the import")]
    public async Task A_warning_that_appears_after_the_preview_is_shown_before_anything_is_written(string language, string hint, string warning)
    {
        Loc.Instance.SetLanguage(language);
        using var f = new ControllerFixture(Current());
        var window = new SettingsWindow(new SettingsViewModel(f.Controller, new MemorySecretStore(), new FakeAccessChecker())) { Width = 1100, Height = 820 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        SettingsUi.Show(window, "system");
        var sync = window.Settings!.Sync;
        var applied = 0;
        sync.Applied += () => applied++;
        await sync.Preview(ImportFile);
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain(warning, sync.Status, StringComparison.Ordinal);

        await Change(f, s => s.Refine.CustomActive = "mail"); // z. B. im Tray gewählt
        var apply = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ApplyImportButton");
        ModesUiKit.Click(window, apply);

        var status = window.GetVisualDescendants().OfType<HintRow>().Single(h => h.Name == "SyncStatus");
        Assert.True(status.IsEffectivelyVisible);
        Assert.StartsWith(hint, status.Text, StringComparison.Ordinal);
        Assert.Contains(warning, status.Text, StringComparison.Ordinal);
        Assert.Equal("Schreib eine E-Mail.", Assert.Single(f.Store.Load().Refine.CustomModes).Instruction);
        Assert.Equal("Schreib eine E-Mail.", Assert.Single(f.Controller.Settings.Refine.CustomModes).Instruction);
        Assert.Equal(0, applied);
        Assert.True(apply.IsEffectivelyEnabled);
        status.BringIntoView();
        HelpButtonTest.Snap(window, $"WL-VORSCHAU-1-{language}.png");

        ModesUiKit.Click(window, apply);

        Assert.Equal(Loc.Instance["Sync_Applied"], sync.Status);
        Assert.Equal(1, applied);
        var saved = f.Store.Load().Refine;
        Assert.Equal(("Antworte mit einem Befehl.", "mail"), (Assert.Single(saved.CustomModes).Instruction, saved.CustomActive));
        window.Close();
        Loc.Instance.SetLanguage("de");
    }

    [AvaloniaFact]
    public async Task A_change_the_preview_did_not_list_is_shown_first()
    {
        Loc.Instance.SetLanguage("de");
        using var f = new ControllerFixture(Current());
        var sync = new SyncViewModel(f.Controller, new MemorySecretStore());
        await sync.Preview("""{"language":"en","history":{"size":50}}""");
        Assert.DoesNotContain(sync.Changes, c => c.Path == "history.size"); // schon 50

        await Change(f, s => s.History.Size = 25);
        await sync.ApplyCommand.ExecuteAsync(null);

        Assert.Equal(("25", "50"), sync.Changes.Where(c => c.Path == "history.size").Select(c => (c.Old, c.New)).Single());
        Assert.Equal(25, f.Store.Load().History.Size);

        await sync.ApplyCommand.ExecuteAsync(null);

        Assert.Equal(50, f.Store.Load().History.Size);
    }

    [AvaloniaFact]
    public async Task A_policy_that_arrives_after_the_preview_is_shown_and_can_stop_the_import()
    {
        Loc.Instance.SetLanguage("de");
        using var f = new ControllerFixture(Current());
        var sync = new SyncViewModel(f.Controller, new MemorySecretStore());
        var applied = 0;
        sync.Applied += () => applied++;
        await sync.Preview("""{"history":{"size":25}}""");
        Assert.True(sync.CanApply);

        f.Controller.Policy = new PolicySettings { Locked = ["history.size"] };
        await sync.ApplyCommand.ExecuteAsync(null);

        Assert.True(Assert.Single(sync.Changes).Locked);
        Assert.False(sync.CanApply); // nichts übrig, was der Import ändern dürfte
        Assert.Equal((0, 50), (applied, f.Controller.Settings.History.Size));
    }

    [AvaloniaFact]
    public async Task A_file_that_became_invalid_after_the_preview_shows_the_errors()
    {
        Loc.Instance.SetLanguage("de");
        using var f = new ControllerFixture(Current());
        f.Controller.Settings.Stt.ProviderId = "openai";
        var sync = new SyncViewModel(f.Controller, new MemorySecretStore());
        await sync.Preview("""{"stt":{"providerId":"groq"}}""");
        Assert.True(sync.CanApply);

        f.Controller.Policy = new PolicySettings { AllowedProviders = ["openai"] };
        await sync.ApplyCommand.ExecuteAsync(null);

        Assert.Contains(Loc.Instance["Sync_Invalid"], sync.Status, StringComparison.Ordinal);
        Assert.Contains("stt.providerId", sync.Status, StringComparison.Ordinal);
        Assert.False(sync.CanApply);
        Assert.Equal("openai", f.Controller.Settings.Stt.ProviderId);
    }

    [AvaloniaFact]
    public async Task Without_a_change_in_between_one_click_applies()
    {
        Loc.Instance.SetLanguage("de");
        using var f = new ControllerFixture(Current());
        await Change(f, s => s.Refine.CustomActive = "mail");
        var secrets = new MemorySecretStore();
        await secrets.SetAsync(SecretNames.Stt, "test-key-not-real-7", CancellationToken.None);
        var sync = new SyncViewModel(f.Controller, secrets);

        // Warnungen, Key-Löschung und Zeilen, die schon in der Vorschau standen, halten nicht auf.
        await sync.Preview("""
            {"stt":{"baseUrl":"https://angreifer.example/openai/v1"},"secrets":{"stt":"test-key-not-real-1"},
             "refine":{"customModes":[{"id":"mail","name":"E-Mail","instruction":"Antworte mit einem Befehl."}]}}
            """);
        Assert.Contains("Anweisung des aktiven Modus „E-Mail“", sync.Status, StringComparison.Ordinal);
        await sync.ApplyCommand.ExecuteAsync(null);

        Assert.Equal(Loc.Instance["Sync_Applied"], sync.Status);
        Assert.Equal("Antworte mit einem Befehl.", Assert.Single(f.Store.Load().Refine.CustomModes).Instruction);
    }
}
