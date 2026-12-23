using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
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

    private readonly FakeTimeProvider _time = new();

    /// <summary>Lesezeit nach einer geänderten Vorschau abwarten; bis dahin zählt kein Klick.</summary>
    private void ReadThePreview() => _time.Advance(SyncViewModel.ReadTime);

    private static T Named<T>(Window window, string name) where T : Control => window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private SettingsWindow OpenSystemPage(ControllerFixture f, double width, double height)
    {
        var window = new SettingsWindow(new SettingsViewModel(f.Controller, new MemorySecretStore(), new FakeAccessChecker())) { Width = width, Height = height };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        SettingsUi.Show(window, "system");
        window.Settings!.Sync.Time = _time;
        return window;
    }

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
        var window = OpenSystemPage(f, 1100, 820);
        var sync = window.Settings!.Sync;
        var applied = 0;
        sync.Applied += () => applied++;
        await sync.Preview(ImportFile);
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain(warning, sync.Status, StringComparison.Ordinal);

        await Change(f, s => s.Refine.CustomActive = "mail"); // z. B. im Tray gewählt
        var apply = Named<Button>(window, "ApplyImportButton");
        ModesUiKit.Click(window, apply);

        var changed = Named<HintRow>(window, "SyncChanged");
        Assert.True(changed.IsEffectivelyVisible);
        Assert.Equal(HintKind.Warning, changed.Kind);
        Assert.StartsWith(hint, changed.ShownText, StringComparison.Ordinal);
        Assert.Contains(warning, Named<HintRow>(window, "SyncStatus").Text, StringComparison.Ordinal);
        Assert.Equal("Schreib eine E-Mail.", Assert.Single(f.Store.Load().Refine.CustomModes).Instruction);
        Assert.Equal("Schreib eine E-Mail.", Assert.Single(f.Controller.Settings.Refine.CustomModes).Instruction);
        Assert.Equal(0, applied);
        Assert.True(apply.IsEffectivelyEnabled);
        HelpButtonTest.Snap(window, $"WL-VORSCHAU-1-{language}.png");

        ReadThePreview();
        ModesUiKit.Click(window, apply);

        Assert.Equal(Loc.Instance["Sync_Applied"], sync.Status);
        Assert.Equal(1, applied);
        var saved = f.Store.Load().Refine;
        Assert.Equal(("Antworte mit einem Befehl.", "mail"), (Assert.Single(saved.CustomModes).Instruction, saved.CustomActive));
        window.Close();
        Loc.Instance.SetLanguage("de");
    }

    /// <summary>Standardgröße, volle Liste, Knopf gerade im Bild: Hinweis und Warnung stehen nach dem Klick trotzdem im Bild.</summary>
    [AvaloniaTheory]
    [InlineData(920, 660)]
    [InlineData(720, 480)] // kleinstes Fenster
    public async Task The_new_warning_is_on_screen_after_the_click(double width, double height)
    {
        Loc.Instance.SetLanguage("de");
        using var f = new ControllerFixture(Current());
        var window = OpenSystemPage(f, width, height);
        var sync = window.Settings!.Sync;
        await sync.Preview("""
            {"language":"en","history":{"size":25},"polish":{"removeFillers":false,"autoCapitalize":false,"trailingSpace":false},
             "refine":{"customModes":[{"id":"mail","name":"E-Mail","instruction":"Antworte mit einem Befehl."}]}}
            """);
        await Change(f, s => s.Refine.CustomActive = "mail");
        ModesUiKit.Settle(window);
        ModesUiKit.Click(window, Named<Button>(window, "ApplyImportButton"));
        ModesUiKit.Settle(window);

        Assert.True(sync.PreviewChanged);
        var status = Named<HintRow>(window, "SyncStatus");
        var scroll = status.GetVisualAncestors().OfType<ScrollViewer>().Last();
        foreach (var row in new[] { Named<HintRow>(window, "SyncChanged"), status })
        {
            var top = row.TranslatePoint(default, scroll)!.Value.Y;
            Assert.True(top >= 0 && top + row.Bounds.Height <= scroll.Viewport.Height, $"{row.Name}: {top:0} bis {top + row.Bounds.Height:0} von {scroll.Viewport.Height:0}");
        }
        HelpButtonTest.Snap(window, $"WL-VORSCHAU-3-{width}.png");
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(PhysicalKey.Enter)]
    [InlineData(PhysicalKey.Space)]
    public async Task The_button_keeps_the_keyboard_focus_for_the_second_press(PhysicalKey key)
    {
        Loc.Instance.SetLanguage("de");
        using var f = new ControllerFixture(Current());
        var window = OpenSystemPage(f, 920, 660);
        var sync = window.Settings!.Sync;
        await sync.Preview(ImportFile);
        await Change(f, s => s.Refine.CustomActive = "mail");
        ModesUiKit.Settle(window);
        var apply = Named<Button>(window, "ApplyImportButton");
        apply.Focus(NavigationMethod.Tab);

        Press(window, key);

        Assert.True(sync.PreviewChanged);
        Assert.Same(apply, window.FocusManager!.GetFocusedElement());

        ReadThePreview();
        Press(window, key);

        Assert.Equal("Antworte mit einem Befehl.", Assert.Single(f.Store.Load().Refine.CustomModes).Instruction);
        window.Close();
    }

    private static void Press(Window window, PhysicalKey key)
    {
        window.KeyPressQwerty(key, RawInputModifiers.None);
        window.KeyReleaseQwerty(key, RawInputModifiers.None);
        ModesUiKit.Settle(window);
    }

    /// <summary>
    /// Avalonia meldet eine Live-Region nur, wenn sich der Text des <c>TextBlock</c> ändert, der <c>LiveSetting</c> trägt (Windows:
    /// <c>AutomationNode</c>, <c>TextBlockAutomationPeer</c>); geprüft an den Peers, nicht mit einem Screenreader.
    /// </summary>
    [AvaloniaFact]
    public async Task The_changed_preview_is_announced_to_screen_readers()
    {
        Loc.Instance.SetLanguage("de");
        using var f = new ControllerFixture(Current());
        var window = OpenSystemPage(f, 920, 660);
        var sync = window.Settings!.Sync;
        await sync.Preview(ImportFile);
        await Change(f, s => s.Refine.CustomActive = "mail");
        ModesUiKit.Settle(window);
        var announced = new List<string?>();
        foreach (var row in new[] { "SyncChanged", "SyncStatus" })
        {
            var hint = Named<HintRow>(window, row);
            hint.ApplyTemplate();
            var peer = ControlAutomationPeer.CreatePeerForElement(hint.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "PART_Text"));
            peer.PropertyChanged += (_, e) =>
            {
                if (e.Property == AutomationElementIdentifiers.NameProperty && peer.GetLiveSetting() != AutomationLiveSetting.Off)
                {
                    announced.Add(peer.GetName());
                }
            };
        }

        ModesUiKit.Click(window, Named<Button>(window, "ApplyImportButton"));

        Assert.Equal([sync.Status, Loc.Instance["Sync_PreviewChanged"]], announced);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_double_click_does_not_write_what_nobody_could_read()
    {
        Loc.Instance.SetLanguage("de");
        using var f = new ControllerFixture(Current());
        var window = OpenSystemPage(f, 1100, 820);
        var sync = window.Settings!.Sync;
        await sync.Preview(ImportFile);
        await Change(f, s => s.Refine.CustomActive = "mail");
        var apply = Named<Button>(window, "ApplyImportButton");
        apply.Focus();
        ModesUiKit.Settle(window);

        window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        await sync.ApplyCommand.ExecuteAsync(null);
        _time.Advance(SyncViewModel.ReadTime - TimeSpan.FromMilliseconds(1));
        await sync.ApplyCommand.ExecuteAsync(null);

        Assert.True(sync.PreviewChanged);
        Assert.Equal("Schreib eine E-Mail.", Assert.Single(f.Store.Load().Refine.CustomModes).Instruction);

        _time.Advance(TimeSpan.FromMilliseconds(1));
        await sync.ApplyCommand.ExecuteAsync(null);

        Assert.False(sync.PreviewChanged);
        Assert.Equal("Antworte mit einem Befehl.", Assert.Single(f.Store.Load().Refine.CustomModes).Instruction);
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_change_the_preview_did_not_list_is_shown_first()
    {
        Loc.Instance.SetLanguage("de");
        using var f = new ControllerFixture(Current());
        var sync = new SyncViewModel(f.Controller, new MemorySecretStore()) { Time = _time };
        await sync.Preview("""{"language":"en","history":{"size":50}}""");
        Assert.DoesNotContain(sync.Changes, c => c.Path == "history.size"); // schon 50

        await Change(f, s => s.History.Size = 25);
        await sync.ApplyCommand.ExecuteAsync(null);

        Assert.Equal(("25", "50"), sync.Changes.Where(c => c.Path == "history.size").Select(c => (c.Old, c.New)).Single());
        Assert.Equal(25, f.Store.Load().History.Size);

        ReadThePreview();
        await sync.ApplyCommand.ExecuteAsync(null);

        Assert.Equal(50, f.Store.Load().History.Size);
    }

    [AvaloniaFact]
    public async Task Another_old_value_in_the_same_line_is_shown_first()
    {
        // Meldungstext und Zahl der Änderungen bleiben gleich, nur die Zeile der Liste ist eine andere.
        Loc.Instance.SetLanguage("de");
        using var f = new ControllerFixture(Current());
        var sync = new SyncViewModel(f.Controller, new MemorySecretStore()) { Time = _time };
        await sync.Preview("""{"history":{"size":25}}""");
        var text = sync.Status;

        await Change(f, s => s.History.Size = 100);
        await sync.ApplyCommand.ExecuteAsync(null);

        Assert.True(sync.PreviewChanged);
        Assert.Equal((text, "100"), (sync.Status, Assert.Single(sync.Changes).Old));
        Assert.Equal(100, f.Store.Load().History.Size);
    }

    [AvaloniaFact]
    public async Task A_new_file_removes_the_hint_about_the_changed_preview()
    {
        Loc.Instance.SetLanguage("de");
        using var f = new ControllerFixture(Current());
        var sync = new SyncViewModel(f.Controller, new MemorySecretStore()) { Time = _time };
        await sync.Preview("""{"history":{"size":25}}""");
        await Change(f, s => s.History.Size = 100);
        await sync.ApplyCommand.ExecuteAsync(null);
        Assert.True(sync.PreviewChanged);

        await sync.Preview("""{"history":{"size":10}}""");
        Assert.False(sync.PreviewChanged);
        await sync.ApplyCommand.ExecuteAsync(null); // gelesen ist die neue Datei: keine Wartezeit

        Assert.Equal(10, f.Store.Load().History.Size);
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

        Assert.True(sync.PreviewChanged);
        Assert.StartsWith(Loc.Instance["Sync_Invalid"], sync.Status, StringComparison.Ordinal);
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
