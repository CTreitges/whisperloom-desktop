using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WhisperLoom.App.Design;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.Tests.Settings;
using WhisperLoom.App.Tray;
using WhisperLoom.App.ViewModels;
using WhisperLoom.App.ViewModels.Settings;
using WhisperLoom.App.Views;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Tests.ReviewFix;

/// <summary>
/// Nacharbeit Gesamtprüfung (WD-FIXES): G1 gelöschter eigener Modus blieb aktiv und brach danach Export, Import und
/// Firmenvorgaben; G2 bei IT-gesperrter Stufe nannten Tray und Bühne den eigenen Modus statt der benutzten Stufe; G3 der
/// Standard-Modus im offenen Einstellungsfenster beendete einen erst danach aktivierten eigenen Modus nicht.
/// Wege: echtes Einstellungsfenster (Seite „Modi“), echter Controller-Weg wie Tray/Overlay (<c>SelectMode</c>), echte
/// Sync-Seite, <see cref="Provisioning.Plan"/>, echtes Tray-Menü und echte Bühne; gespeicherte Einstellung neu gelesen.
/// </summary>
public sealed class ReviewFixGesamtTest
{
    internal static WhisperLoomSettings TwoModes(string active = "") => new()
    {
        Refine = new RefineSettings
        {
            Stage = "polish",
            PromptEnabled = true,
            CustomModes =
            [
                new CustomMode { Id = "mail", Name = "E-Mail", Instruction = "Schreib eine E-Mail." },
                new CustomMode { Id = "note", Name = "Notiz", Instruction = "Kurze Notiz." },
            ],
            CustomActive = active,
        },
    };

    internal static SettingsWindow OpenSettings(ControllerFixture f, string page)
    {
        Loc.Instance.SetLanguage("de");
        var window = new SettingsWindow(new SettingsViewModel(f.Controller, new MemorySecretStore(), new FakeAccessChecker())) { Width = 900, Height = 1100 };
        window.Show();
        SettingsUi.Show(window, page);
        return window;
    }

    internal static Button DeleteButton(Window window, string modeName) =>
        ModesUiKit.Named<ItemsControl>(window, "ModeList").GetVisualDescendants().OfType<Button>()
            .First(b => b.DataContext is CustomModeRow r && r.Name == modeName && (b.Content as string) == "Löschen");

    [AvaloniaFact]
    public async Task G1_deleting_a_mode_activated_while_the_window_is_open_ends_it()
    {
        using var f = new ControllerFixture(TwoModes());
        var window = OpenSettings(f, "modes");

        f.Controller.SelectMode(CustomModeRules.CustomPrefix + "mail"); // wie Tray, Overlay, Hotkey bei offenem Fenster
        Assert.Equal("mail", f.Store.Load().Refine.CustomActive);
        ModesUiKit.Settle(window); // seit R2 (Runde 2) baut die Seite die Liste beim Live-Wechsel neu
        ModesUiKit.Click(window, DeleteButton(window, "E-Mail"));
        await window.Settings!.Pending;

        var saved = f.Store.Load().Refine;
        Assert.DoesNotContain(saved.CustomModes, m => m.Id == "mail");
        Assert.Equal("", saved.CustomActive);
        Assert.Empty(SyncValidator.Validate(f.Store.Load()));
        window.Close();
    }

    [Fact]
    public void G1_provisioning_with_custom_modes_while_a_local_custom_mode_is_active_is_accepted()
    {
        var current = TwoModes(active: "mail");
        var plan = Provisioning.Plan(current, SyncDocument.Parse("""
            {"refine":{"customModes":[{"id":"it","name":"IT","instruction":"Firmenvorgabe."}]}}
            """));

        Assert.Empty(plan.Errors);
        Assert.Equal("", plan.Settings!.Refine.CustomActive);
        Assert.Equal(["it"], plan.Settings.Refine.CustomModes.Select(m => m.Id));
        Assert.Contains(plan.Warnings, w => w.Contains("„E-Mail“", StringComparison.Ordinal)); // V6: Name des entfernten Modus
    }

    [AvaloniaFact]
    public async Task G1_import_without_custom_active_on_the_sync_page_is_accepted_and_warns()
    {
        using var f = new ControllerFixture(TwoModes(active: "mail"));
        var window = OpenSettings(f, "system");
        var vm = window.Settings!;

        await vm.Sync.Preview("""{"refine":{"customModes":[{"id":"note","name":"Notiz","instruction":"Kurze Notiz."}]}}""");
        Dispatcher.UIThread.RunJobs();
        var status = window.GetVisualDescendants().OfType<HintRow>().Single(h => h.Name == "SyncStatus").Text!;
        Assert.Contains(Loc.Instance.Format("Fix_SyncModeActiveMissing", "E-Mail"), status, StringComparison.Ordinal); // V6: Name
        await vm.Sync.ApplyCommand.ExecuteAsync(null);

        var saved = f.Store.Load().Refine;
        Assert.Equal(["note"], saved.CustomModes.Select(m => m.Id));
        Assert.Equal("", saved.CustomActive);
        window.Close();
    }

    [AvaloniaFact]
    public void G2_locked_stage_wins_over_an_active_custom_mode_in_every_display()
    {
        Loc.Instance.SetLanguage("de");
        using var f = new ControllerFixture(TwoModes(active: "mail"));
        f.Controller.Policy = new PolicySettings { Locked = ["refine.stage"] };
        var polish = Loc.Instance["Stage_polish"];

        Assert.Equal("polish", f.Controller.ActiveModeKey);
        var tray = new TrayMenu(f.Controller, _ => { });
        var items = Walk(tray.Menu).ToList();
        Assert.Contains(items, i => i.Header == $"{Loc.Instance["Menu_Mode"]}: {polish}");
        Assert.Equal([polish], items.Where(i => i.IsChecked).Select(i => i.Header));
        Assert.EndsWith(polish, tray.ToolTip, StringComparison.Ordinal);

        var stage = new StageWindow(new StageViewModel(f.Controller, () => { }, () => { })) { Width = 1200, Height = 700 };
        stage.Show();
        ModesUiKit.Settle(stage);
        Assert.Equal(Loc.Instance.Format("Stage_Current", polish), ModesUiKit.Named<TextBlock>(stage, "StageRun").Text);
        stage.Close();
    }

    [AvaloniaFact]
    public async Task G3_changing_the_default_mode_ends_a_custom_mode_activated_while_the_window_is_open()
    {
        using var f = new ControllerFixture(TwoModes());
        var window = OpenSettings(f, "modes");
        var vm = window.Settings!;

        f.Controller.SelectMode(CustomModeRules.CustomPrefix + "note");
        vm.Stage = vm.Stages.First(c => c.Value == "beautify");
        await vm.Pending;

        var saved = f.Store.Load().Refine;
        Assert.Equal("beautify", saved.Stage);
        Assert.Equal("", saved.CustomActive);
        Assert.Equal(2, saved.CustomModes.Count);
        window.Close();
    }

    [Fact]
    public void Detail_import_errors_and_stage_errors_say_mode()
    {
        using var f = new ControllerFixture(TwoModes());
        var preview = SyncImport.Preview(new WhisperLoomSettings(), SyncDocument.Parse("""{"llm":{"stageModels":{"xyz":"m"}}}"""),
            PolicySettings.None, []);

        Assert.Contains(preview.Errors, e => e.StartsWith("llm.stageModels.xyz: Modus unbekannt", StringComparison.Ordinal));
        Assert.StartsWith("Modus nicht wählbar: xyz", Assert.Throws<ArgumentException>(() => f.Controller.SetStage("xyz")).Message, StringComparison.Ordinal);
    }

    private static IEnumerable<NativeMenuItem> Walk(NativeMenu menu)
    {
        foreach (var item in menu.Items.OfType<NativeMenuItem>())
        {
            yield return item;
            if (item.Menu is { } sub)
            {
                foreach (var inner in Walk(sub))
                {
                    yield return inner;
                }
            }
        }
    }
}
