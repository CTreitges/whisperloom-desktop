using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using WhisperLoom.App.Design;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Setup;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.ViewModels;
using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using static WhisperLoom.App.Tests.Setup.SetupUiTest;

namespace WhisperLoom.App.Tests.Setup;

/// <summary>
/// Kompass 01a27cef, Akzeptanz 3: Was der Nutzer im Assistenten schon gewählt oder getippt hat, übersteht den Neuaufbau nach
/// <c>provision</c> + <c>reload</c>, soweit es nicht gesperrt ist; vermischt wird dabei nichts, was zusammengehört.
/// </summary>
public sealed class SetupReloadInputTest
{
    /// <summary>Andere Felder als die im Assistenten geänderten, nichts gesperrt.</summary>
    private const string Unrelated = """{"history":{"size":250}}""";

    public SetupReloadInputTest() => Loc.Instance.SetLanguage("de");

    private static Choice Pick(IEnumerable<Choice> choices, string value) => choices.Single(c => c.Value == value);

    private static void ChooseOwnServer(SetupReloadRig rig)
    {
        rig.GoTo(SetupStep.Recognition);
        rig.Vm.Settings.SttProvider = Pick(rig.Vm.Settings.SttProviders, ProviderCatalog.CustomId);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public async Task Choices_made_before_the_reload_stay_selected_and_are_saved()
    {
        using var rig = new SetupReloadRig();
        var window = Show(rig.Vm);
        Named<ComboBox>(window, "LanguageBox").SelectedItem = Pick(rig.Vm.Settings.Languages, "en");
        rig.GoTo(SetupStep.Microphone);
        Dispatcher.UIThread.RunJobs();
        Named<ComboBox>(window, "MicrophoneBox").SelectedItem = Pick(rig.Vm.Settings.Microphones, "USB-Mikrofon");

        await rig.ProvisionAsync(Unrelated);

        Assert.Equal(SetupStep.Microphone, rig.Vm.Current); // gleicher Schritt
        Assert.Equal("USB-Mikrofon", ((Choice)Named<ComboBox>(window, "MicrophoneBox").SelectedItem!).Value);
        Assert.Equal("en", ((Choice)Named<ComboBox>(window, "LanguageBox").SelectedItem!).Value);
        var saved = await rig.FinishAsync();
        Assert.Equal(("en", "USB-Mikrofon", 250), (saved.Language, Services.SettingsStore.Desktop(saved).Microphone, saved.History.Size));
    }

    [AvaloniaFact]
    public async Task Every_step_shows_the_new_values_and_stays_usable()
    {
        // Beim Tausch der Listen darf keine Auswahl leer in die neue Arbeitskopie zurückschreiben.
        using var rig = new SetupReloadRig();
        var window = Show(rig.Vm);
        foreach (var (step, box, json, value) in new[]
        {
            (SetupStep.Language, "LanguageBox", """{"language":"fr"}""", "fr"),
            (SetupStep.Language, "UiLanguageBox", """{"desktop":{"uiLanguage":"en"}}""", "en"),
            (SetupStep.Recognition, "ProviderBox", """{"stt":{"providerId":"groq"}}""", "groq"),
            (SetupStep.Recognition, "EngineBox", """{"engine":"offline"}""", "offline"),
            (SetupStep.Stage, "StageBox", """{"refine":{"stage":"summarize"}}""", "summarize"),
        })
        {
            rig.GoTo(step);
            Dispatcher.UIThread.RunJobs();

            await rig.ProvisionAsync(json);

            var control = Named<Control>(window, box);
            var shown = control is ComboBox combo ? combo.SelectedItem : ((OptionGroup)control).SelectedItem;
            Assert.Equal((box, value), (box, ((Choice?)shown)?.Value));
        }
        var saved = await rig.FinishAsync();
        Assert.Equal(("fr", "groq", "offline", "summarize"), (saved.Language, saved.Stt.ProviderId, saved.Engine, saved.Refine.Stage));
    }

    [AvaloniaFact]
    public async Task Server_address_and_model_typed_but_not_left_yet_are_kept()
    {
        using var rig = new SetupReloadRig();
        var window = Show(rig.Vm);
        ChooseOwnServer(rig);
        ModesUiKit.Type(window, Named<TextBox>(window, "ServerUrlBox"), "https://stt.example.test/v1");
        ModesUiKit.Type(window, Named<TextBox>(window, "ServerModelBox"), "mein-modell"); // Fokus bleibt im Feld

        await rig.ProvisionAsync(Unrelated);

        Assert.Equal("https://stt.example.test/v1", Named<TextBox>(window, "ServerUrlBox").Text);
        Assert.Equal("mein-modell", Named<TextBox>(window, "ServerModelBox").Text);
        var saved = await rig.FinishAsync();
        Assert.Equal((ProviderCatalog.CustomId, "https://stt.example.test/v1", "mein-modell"), (saved.Stt.ProviderId, saved.Stt.BaseUrl, saved.Stt.Model));
    }

    [AvaloniaFact]
    public async Task A_typed_key_stays_in_the_open_field_and_can_be_saved()
    {
        using var rig = new SetupReloadRig();
        var window = Show(rig.Vm);
        rig.GoTo(SetupStep.Recognition);
        rig.Vm.Settings.SttKey.ReplaceCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        var old = rig.Vm.Settings.SttKey;
        old.NewValue = "test-key-not-real-1";

        await rig.ProvisionAsync(Unrelated);

        var field = rig.Vm.Settings.SttKey;
        Assert.NotSame(old, field);
        Assert.Equal("", old.NewValue); // die alte Kopie behält keinen Key
        Assert.True(field.IsReplacing);
        await field.SaveKeyCommand.ExecuteAsync(null);
        Assert.Equal("test-key-not-real-1", await rig.Secrets.GetAsync(SecretNames.Stt, CancellationToken.None));
        window.Close();
    }

    [AvaloniaFact]
    public async Task A_provider_locked_meanwhile_does_not_get_the_typed_server_or_key()
    {
        // Adresse und Key waren für den eigenen Server; mit dem jetzt festen Anbieter gingen Diktate und Key sonst dorthin.
        using var rig = new SetupReloadRig();
        ChooseOwnServer(rig);
        rig.Vm.ServerUrl = "https://stt.example.test/v1";
        rig.Vm.ServerModel = "mein-modell";
        rig.Vm.Settings.SttKey.ReplaceCommand.Execute(null);
        rig.Vm.Settings.SttKey.NewValue = "test-key-not-real-2";

        await rig.ProvisionAsync("""{"stt":{"providerId":"groq"},"policy":{"lockSettings":["stt.providerId"]}}""");

        Assert.Equal("", rig.Vm.Settings.SttKey.NewValue);
        var saved = await rig.FinishAsync();
        Assert.Equal(("groq", "", ""), (saved.Stt.ProviderId, saved.Stt.BaseUrl, saved.Stt.Model));
    }

    [AvaloniaFact]
    public async Task A_chosen_provider_does_not_get_the_address_the_it_set_for_another()
    {
        using var rig = new SetupReloadRig();
        rig.GoTo(SetupStep.Recognition);
        rig.Vm.Settings.SttProvider = Pick(rig.Vm.Settings.SttProviders, "groq");

        await rig.ProvisionAsync("""{"stt":{"providerId":"custom","baseUrl":"https://stt.firma.test/v1","model":"firma"}}""");
        var saved = await rig.FinishAsync();

        Assert.Equal(("groq", ""), (saved.Stt.ProviderId, saved.Stt.BaseUrl));
    }

    [AvaloniaFact]
    public async Task A_model_removed_before_the_reload_stays_removed_and_new_ones_stay()
    {
        using var rig = new SetupReloadRig(ModelLists.With("alt", "bleibt"));
        ModelLists.Remove(rig.Vm, "alt");

        await rig.ProvisionAsync(ModelLists.Json("alt", "bleibt", "firma"));
        var saved = await rig.FinishAsync();

        Assert.Equal(["bleibt", "firma"], saved.Offline.CustomModels.Select(m => m.Name));
    }

    [AvaloniaFact]
    public async Task A_chosen_model_file_the_it_removed_falls_back_to_the_model_of_the_it()
    {
        using var rig = new SetupReloadRig(ModelLists.With("alt", "bleibt"));
        rig.Vm.Settings.Local.CustomModels.Single(m => m.Name == "alt").IsSelected = true;

        await rig.ProvisionAsync("""{"offline":{"model":"custom:bleibt","customModels":[{"name":"bleibt","path":"C:/modelle/bleibt.bin"}]}}""");
        var saved = await rig.FinishAsync();

        Assert.Equal("custom:bleibt", saved.Offline.Model);
    }

    [AvaloniaFact]
    public async Task A_removed_model_file_the_it_now_selects_comes_back()
    {
        using var rig = new SetupReloadRig(ModelLists.With("alt", "bleibt"));
        ModelLists.Remove(rig.Vm, "alt");

        await rig.ProvisionAsync("""{"offline":{"model":"custom:alt"},"policy":{"lockSettings":true}}""");
        var saved = await rig.FinishAsync(); // sonst „nennt keinen Eintrag in offline.customModels“, ohne Ausweg

        Assert.Equal(("custom:alt", 2), (saved.Offline.Model, saved.Offline.CustomModels.Count));
    }

    [AvaloniaFact]
    public async Task Model_rows_live_on_so_a_running_download_stays_visible_and_selectable()
    {
        using var rig = new SetupReloadRig(ModelLists.With());
        var rows = rig.Vm.Settings.Local.Models;

        await rig.ProvisionAsync(Unrelated);

        Assert.Same(rows, rig.Vm.Settings.Local.Models); // Fortschritt und „Anhalten“ hängen an der Zeile
        var other = rows.First(m => !m.IsSelected);
        other.IsSelected = true;
        Assert.Same(other, rig.Vm.SelectedModel);
        Assert.Equal(other.Model.Id, (await rig.FinishAsync()).Offline.Model);
    }

    [AvaloniaFact]
    public async Task The_accepted_preset_mode_survives_but_a_mode_set_by_the_it_wins_over_it()
    {
        using (var kept = new SetupReloadRig())
        {
            kept.GoTo(SetupStep.Hotkey); // „Glätten“ war vorgewählt (R-19), „Weiter“ geklickt
            Assert.Equal("polish", kept.Vm.Settings.Stage.Value);
            await kept.ProvisionAsync(Unrelated);
            Assert.Equal("polish", (await kept.FinishAsync()).Refine.Stage);
        }
        using var set = new SetupReloadRig();
        set.GoTo(SetupStep.Stage);
        await set.ProvisionAsync("""{"refine":{"stage":"beautify"}}""");
        Assert.Equal("beautify", set.Vm.Settings.Stage.Value);
        Assert.Equal("beautify", (await set.FinishAsync()).Refine.Stage);
    }

    [AvaloniaFact]
    public async Task A_mode_the_it_set_to_the_preset_value_is_not_reset_by_the_preset()
    {
        using var rig = new SetupReloadRig();
        rig.GoTo(SetupStep.Stage); // „Glätten“ vorgewählt
        await rig.ProvisionAsync("""{"refine":{"stage":"polish"}}""");

        rig.Vm.Back();
        rig.Vm.Settings.SttProvider = Pick(rig.Vm.Settings.SttProviders, "elevenlabs"); // ohne Textmodell: die Vorwahl hieße „Aus“
        rig.Vm.Next();

        Assert.Equal("polish", rig.Vm.Settings.Stage.Value);
    }

    [AvaloniaFact]
    public async Task A_mode_chosen_by_the_user_wins_over_an_open_one_of_the_it()
    {
        using var rig = new SetupReloadRig();
        rig.GoTo(SetupStep.Stage);
        rig.Vm.Settings.Stage = Pick(rig.Vm.Settings.Stages, "summarize");

        await rig.ProvisionAsync("""{"refine":{"customModes":[{"id":"mail","name":"E-Mail","instruction":"Schreib.","model":""}],"customActive":"mail"}}""");
        Assert.Equal("mail", rig.Live.Refine.CustomActive);
        var saved = await rig.FinishAsync();

        Assert.Equal(("summarize", ""), (saved.Refine.Stage, saved.Refine.CustomActive)); // sonst gälte weiter „mail“
        Assert.Equal(["mail"], saved.Refine.CustomModes.Select(m => m.Id));
    }

    /// <summary>„Aus“ statt des aktiven eigenen Modus gewählt: Die gespeicherte Stufe ist dieselbe, geändert ist nur <c>customActive</c>.</summary>
    [AvaloniaFact]
    public async Task Off_chosen_instead_of_an_active_own_mode_survives_the_reload()
    {
        var stored = ModesUiKit.Settings(customs: 2);
        stored.Refine.CustomActive = "m2";
        using var rig = new SetupReloadRig(stored);
        var window = Show(rig.Vm);
        rig.GoTo(SetupStep.Stage);
        Dispatcher.UIThread.RunJobs();
        var box = Named<OptionGroup>(window, "StageBox");
        Assert.Null(box.SelectedItem);
        box.Buttons.Single(b => ((Choice)box.ItemFromContainer(b)!).Value == "off").IsChecked = true;

        await rig.ProvisionAsync(Unrelated);

        Assert.Equal(("off", ""), ((box.SelectedItem as Choice)?.Value, rig.Vm.StageDefaultNote));
        var saved = await rig.FinishAsync();
        Assert.Equal(("off", "", 250), (saved.Refine.Stage, saved.Refine.CustomActive, saved.History.Size));
    }

    /// <summary>Ohne eigene Wahl bleibt der aktive eigene Modus auch nach dem Neuaufbau stehen und wird weiter genannt.</summary>
    [AvaloniaFact]
    public async Task An_active_own_mode_stays_shown_and_active_after_the_reload()
    {
        var stored = ModesUiKit.Settings(customs: 2);
        stored.Refine.CustomActive = "m2";
        using var rig = new SetupReloadRig(stored);
        var window = Show(rig.Vm);
        rig.GoTo(SetupStep.Stage);

        await rig.ProvisionAsync(Unrelated);

        Assert.Null(Named<OptionGroup>(window, "StageBox").SelectedItem);
        // Die Sprache stellt der Neuaufbau auf die des Systems: den erwarteten Text erst jetzt lesen.
        Assert.Equal(Loc.Instance.Format("Setup_StageOwnMode", "Modus 2"), rig.Vm.StageDefaultNote);
        Assert.Equal(("off", "m2"), ((await rig.FinishAsync()).Refine.Stage, rig.Live.Refine.CustomActive));
    }

    [AvaloniaTheory]
    [InlineData("")]
    [InlineData("mail")] // schon vorher aktiv: die Wahl im Assistenten hat ihn beendet, die Sperre nimmt sie zurück
    public async Task A_locked_mode_does_not_end_the_open_own_mode_of_the_it(string before)
    {
        var stored = new WhisperLoomSettings();
        stored.Refine.CustomModes = [new CustomMode { Id = "mail", Name = "E-Mail", Instruction = "Schreib." }];
        stored.Refine.CustomActive = before;
        using var rig = new SetupReloadRig(stored);
        rig.GoTo(SetupStep.Stage);
        rig.Vm.Settings.Stage = Pick(rig.Vm.Settings.Stages, "summarize");

        await rig.ProvisionAsync("""
            {"refine":{"stage":"polish","customModes":[{"id":"mail","name":"E-Mail","instruction":"Schreib.","model":""}],"customActive":"mail"},
             "policy":{"lockSettings":["refine.stage"]}}
            """);
        var saved = await rig.FinishAsync();

        Assert.Equal(("polish", "mail"), (saved.Refine.Stage, saved.Refine.CustomActive));
    }

    [AvaloniaFact]
    public async Task Labels_are_in_the_language_chosen_in_the_wizard()
    {
        using var rig = new SetupReloadRig();
        var other = Loc.OsLanguage() == "de" ? "en" : "de";
        rig.Vm.Settings.UiLanguage = Pick(rig.Vm.Settings.UiLanguages, other);

        await rig.ProvisionAsync(JsonSerializer.Serialize(new { desktop = new { uiLanguage = Loc.OsLanguage() } }));

        Assert.Equal(other, Loc.Instance.Language);
        Assert.Equal(Loc.Instance["Stage_summarize"], Pick(rig.Vm.Settings.Stages, "summarize").Label);
        Loc.Instance.SetLanguage("de");
    }

    [AvaloniaFact]
    public async Task A_running_hotkey_test_still_reports_after_the_rebuild()
    {
        using var f = new ControllerFixture();
        var pressed = new TaskCompletionSource<string?>();
        using var vm = new SetupViewModel(new SettingsViewModel(f.Controller, new MemorySecretStore(), new FakeAccessChecker()),
            new WhisperLoom.App.Setup.SetupState(f.DataDir), null, null, () => pressed.Task, true, "whisperloom toggle");
        var test = vm.Hotkey.TestCommand.ExecuteAsync(null);
        var changed = Services.SettingsMerge.FromJson(Services.SettingsMerge.ToJson(f.Controller.Settings));
        var desktop = Services.SettingsStore.Desktop(changed);
        desktop.HotkeyToggle = "Ctrl+Alt+F9";
        Services.SettingsStore.SetDesktop(changed, desktop);

        await f.Controller.ReloadSettingsAsync(changed);
        Dispatcher.UIThread.RunJobs();
        Assert.True(vm.Hotkey.Waiting);
        pressed.SetResult("Ctrl+Alt+F9");
        await test;

        Assert.True(vm.Hotkey.Recognized); // gegen die neuen Kürzel geprüft
    }

    [AvaloniaFact]
    public async Task The_chosen_ui_language_stays_and_skip_returns_to_the_one_of_the_it()
    {
        using var rig = new SetupReloadRig();
        var window = Show(rig.Vm);
        rig.Vm.Settings.UiLanguage = Pick(rig.Vm.Settings.UiLanguages, "en");

        await rig.ProvisionAsync("""{"desktop":{"uiLanguage":"de"}}""");
        Assert.Equal("en", Loc.Instance.Language);
        Assert.Equal("en", rig.Vm.Settings.UiLanguage.Value);

        // Zurück auf die jetzt gespeicherte Sprache; beim Öffnen galt noch „wie System“.
        var stored = Loc.OsLanguage() == "de" ? "en" : "de";
        await rig.ProvisionAsync(JsonSerializer.Serialize(new { desktop = new { uiLanguage = stored } }));
        rig.Vm.SkipCommand.Execute(null);
        Assert.Equal(stored, Loc.Instance.Language);
        Assert.False(window.IsVisible);
        Loc.Instance.SetLanguage("de");
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_reload_while_saving_still_closes_the_wizard(bool later)
    {
        // „Verlauf aus“ leert beim Speichern den Verlauf; so lange läuft „Fertig“ bzw. „Später fortsetzen“ und der Neuaufbau tauscht die Arbeitskopie.
        using var f = new ControllerFixture(new WhisperLoomSettings { History = new HistorySettings { Enabled = true } });
        var history = new SlowClearHistory();
        var controller = new Services.DictationController(f.Recorder, f.Pipeline, f.Sink, history, f.Log, f.Controller.Settings, f.Store.Save, () => f.Now);
        using var vm = new SetupViewModel(new SettingsViewModel(controller, new MemorySecretStore(), new FakeAccessChecker()), new WhisperLoom.App.Setup.SetupState(f.DataDir),
            null, null, null, true, "whisperloom toggle");
        var closed = 0;
        vm.CloseRequested += () => closed++;
        vm.Settings.HistoryEnabled = false;

        var finish = (later ? vm.LaterCommand : vm.FinishCommand).ExecuteAsync(null);
        await controller.ReloadSettingsAsync(f.Store.Load());
        Dispatcher.UIThread.RunJobs();
        history.Release.SetResult();
        await finish;

        Assert.Equal((1, ""), (closed, vm.Status));
    }

    /// <summary>Verlauf, dessen Leeren wartet, bis der Test <see cref="Release"/> setzt.</summary>
    private sealed class SlowClearHistory : IHistoryStore
    {
        public TaskCompletionSource Release { get; } = new();

        public Task AddAsync(HistoryEntry entry, CancellationToken ct) => Task.CompletedTask;

        public Task<IReadOnlyList<HistoryEntry>> ListAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<HistoryEntry>>([]);

        public Task<HistoryEntry?> GetAsync(string id, CancellationToken ct) => Task.FromResult<HistoryEntry?>(null);

        public Task<bool> DeleteAsync(string id, CancellationToken ct) => Task.FromResult(false);

        public Task ClearAsync(CancellationToken ct) => Release.Task;
    }
}
