using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;
using WhisperLoom.App.Setup;
using WhisperLoom.App.Tests.Management;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.ViewModels;
using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using static WhisperLoom.App.Tests.Setup.SetupUiTest;

namespace WhisperLoom.App.Tests.Setup;

/// <summary>
/// Kompass 01a27cef, Prüferrunde 2: Randfälle des Neuaufbaus – Server, die das Speichern ablehnt, halb getippte und geleerte
/// Adressen, laufende Prüfungen, Sprache nach der Freigabe und wann der Hinweis auf weggefallene Eingaben erscheint.
/// </summary>
public sealed class SetupReloadEdgeTest
{
    private const string Mine = "https://stt.example.test/v1";
    private const string Firm = "https://stt.firma.test/v1";
    private const string Unrelated = """{"history":{"size":250}}""";
    private const string ForcedOffline = "\"engine\":\"offline\",\"offline\":{\"model\":\"small\"},\"policy\":{\"lockSettings\":true}";

    public SetupReloadEdgeTest() => Loc.Instance.SetLanguage("de");

    private static void Choose(SetupReloadRig rig, string provider)
    {
        rig.GoTo(SetupStep.Recognition);
        rig.Vm.Settings.SttProvider = rig.Vm.Settings.SttProviders.Single(p => p.Value == provider);
        Dispatcher.UIThread.RunJobs();
    }

    private static WhisperLoomSettings Stored(string url)
    {
        var s = new WhisperLoomSettings();
        (s.Stt.ProviderId, s.Stt.BaseUrl) = (ProviderCatalog.CustomId, url);
        return s;
    }

    private static WhisperLoomSettings WithEntry()
    {
        var s = new WhisperLoomSettings();
        s.Providers.Custom.Add(new CustomProvider { Id = "alt", Name = "Alt", BaseUrl = "https://alt.example.test/v1" });
        return s;
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_server_that_saving_would_reject_does_not_block_finish_when_its_step_is_gone(bool later)
    {
        using var rig = new SetupReloadRig();
        Choose(rig, ProviderCatalog.CustomId);
        rig.Vm.ServerUrl = "http://server01:8000/v1"; // das Feld nimmt sie an, die Prüfung mit Richtlinie nicht

        await rig.ProvisionAsync("{" + ForcedOffline + "}");
        Assert.True(rig.Vm.InputDropped);
        await (later ? rig.Vm.LaterCommand : rig.Vm.FinishCommand).ExecuteAsync(null);

        Assert.Equal(("", 1), (rig.Vm.Status, rig.Closed));
        Assert.Equal(("openai", ""), (rig.Store.Load().Stt.ProviderId, rig.Store.Load().Stt.BaseUrl));
    }

    [AvaloniaTheory]
    [InlineData("{\"providers\":{\"custom\":[]}," + ForcedOffline + "}")]
    [InlineData("{\"providers\":{\"custom\":[]}}")] // ohne Richtlinie prüft das Speichern nichts: der Eintrag fehlte still
    public async Task A_chosen_entry_the_it_removed_is_not_saved_and_the_wizard_says_so(string json)
    {
        using var rig = new SetupReloadRig(WithEntry());
        Choose(rig, "custom:alt");

        await rig.ProvisionAsync(json);

        Assert.True(rig.Vm.InputDropped);
        Assert.Equal("openai", (await rig.FinishAsync()).Stt.ProviderId);
    }

    [AvaloniaFact]
    public async Task A_model_file_that_is_gone_does_not_take_the_chosen_provider_with_it()
    {
        var before = ModelLists.With("alt");
        using var rig = new SetupReloadRig(before);
        rig.Vm.Settings.Local.CustomModels.Single().IsSelected = true;
        Choose(rig, "groq");

        await rig.ProvisionAsync("""{"language":"fr","offline":{"model":"small","customModels":[]},"policy":{"lockSettings":["language"]}}""");
        var saved = await rig.FinishAsync();

        Assert.Equal(("groq", "small"), (saved.Stt.ProviderId, saved.Offline.Model));
    }

    [AvaloniaFact]
    public async Task A_chosen_entry_that_still_exists_stays()
    {
        using var rig = new SetupReloadRig(WithEntry());
        Choose(rig, "custom:alt");

        await rig.ProvisionAsync("{" + ForcedOffline + "}");

        Assert.False(rig.Vm.InputDropped);
        Assert.Equal("custom:alt", (await rig.FinishAsync()).Stt.ProviderId);
    }

    [AvaloniaFact]
    public async Task A_half_typed_address_replaced_by_the_it_is_reported_and_the_field_shows_the_new_one()
    {
        using var rig = new SetupReloadRig(Stored(Mine));
        var window = Show(rig.Vm);
        rig.GoTo(SetupStep.Recognition);
        Dispatcher.UIThread.RunJobs();
        var box = Named<TextBox>(window, "ServerUrlBox");
        ModesUiKit.Type(window, box, "stt.neu.example.test/v1");

        await rig.ProvisionAsync("""{"stt":{"baseUrl":"https://stt.firma.test/v1"}}""");

        Assert.Equal(Firm, box.Text);
        Assert.True(rig.Vm.InputDropped);
        Assert.Equal(Firm, (await rig.FinishAsync(box)).Stt.BaseUrl); // das verlassene Feld schreibt nichts Altes zurück
    }

    [AvaloniaTheory]
    [InlineData("""{"stt":{"providerId":"openai"}}""")]
    [InlineData("{" + ForcedOffline + "}")]
    public async Task A_half_typed_address_stays_in_view_or_is_reported(string json)
    {
        using var rig = new SetupReloadRig(Stored(Mine));
        var window = Show(rig.Vm);
        rig.GoTo(SetupStep.Recognition);
        Dispatcher.UIThread.RunJobs();
        var box = Named<TextBox>(window, "ServerUrlBox");
        ModesUiKit.Type(window, box, "stt.neu.example.test/v1");

        await rig.ProvisionAsync(json);

        Assert.True(rig.Vm.InputDropped || (Shown(box) && box.Text == "stt.neu.example.test/v1"));
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData("stt.model")]
    [InlineData("stt.baseUrl")]
    public async Task A_locked_part_of_the_same_provider_brings_the_whole_server_of_the_it(string locked)
    {
        using var rig = new SetupReloadRig();
        Choose(rig, ProviderCatalog.CustomId);
        rig.Vm.ServerUrl = Mine;
        rig.Vm.ServerModel = "mein-modell";

        await rig.ProvisionAsync("{\"stt\":{\"providerId\":\"custom\",\"baseUrl\":\"" + Firm + "\",\"model\":\"firma\"},\"policy\":{\"lockSettings\":[\"" + locked + "\"]}}");

        Assert.True(rig.Vm.InputDropped);
        var saved = await rig.FinishAsync();
        Assert.Equal((Firm, "firma"), (saved.Stt.BaseUrl, saved.Stt.Model));
    }

    [AvaloniaFact]
    public async Task A_locked_model_brings_the_provider_it_belongs_to()
    {
        using var rig = new SetupReloadRig();
        Choose(rig, "groq");

        await rig.ProvisionAsync("""{"stt":{"model":"gpt-transcribe"},"policy":{"lockSettings":["stt.model"]}}""");

        Assert.True(rig.Vm.InputDropped);
        var saved = await rig.FinishAsync();
        Assert.Equal(("openai", "gpt-transcribe"), (saved.Stt.ProviderId, saved.Stt.Model));
    }

    [AvaloniaFact]
    public async Task An_address_cleared_for_retyping_gives_way_to_the_new_one_of_the_it()
    {
        using var rig = new SetupReloadRig(Stored(Mine));
        rig.GoTo(SetupStep.Recognition);
        rig.Vm.ServerUrl = "";

        await rig.ProvisionAsync("""{"stt":{"baseUrl":"https://stt.firma.test/v1"}}""");

        Assert.Equal((Firm, false), (rig.Vm.ServerUrl, rig.Vm.InputDropped));
    }

    [AvaloniaTheory]
    [InlineData(",\"model\":\"firma\"", "firma", true)]
    [InlineData("", "neu-modell", false)] // ohne eigenes Modell der IT bleibt das getippte
    public async Task A_model_typed_for_a_cleared_address_does_not_go_to_a_server_of_the_it_with_its_own(string model, string expected, bool dropped)
    {
        using var rig = new SetupReloadRig(Stored(Mine));
        rig.GoTo(SetupStep.Recognition);
        rig.Vm.ServerUrl = "";
        rig.Vm.ServerModel = "neu-modell";

        await rig.ProvisionAsync("{\"stt\":{\"baseUrl\":\"" + Firm + "\"" + model + "}}");

        Assert.Equal((Firm, expected, dropped), (rig.Vm.ServerUrl, rig.Vm.ServerModel, rig.Vm.InputDropped));
    }

    [AvaloniaFact]
    public async Task A_locked_own_mode_that_overrules_the_chosen_stage_is_reported()
    {
        using var rig = new SetupReloadRig();
        rig.GoTo(SetupStep.Stage);
        rig.Vm.Settings.Stage = rig.Vm.Settings.Stages.Single(s => s.Value == "summarize");

        await rig.ProvisionAsync("""
            {"refine":{"customModes":[{"id":"mail","name":"E-Mail","instruction":"Schreib.","model":""}],"customActive":"mail"},
             "policy":{"lockSettings":["refine.customActive"]}}
            """);

        Assert.True(rig.Vm.InputDropped);
        rig.Vm.Next(); // gelesen; danach ändert die IT etwas ohne Bezug
        await rig.QueueAsync("import", Unrelated);
        Dispatcher.UIThread.RunJobs();
        Assert.False(rig.Vm.InputDropped);
        Assert.Equal("mail", (await rig.FinishAsync()).Refine.CustomActive);
    }

    [AvaloniaFact]
    public async Task The_note_needs_an_input_of_the_user_and_survives_a_second_reload()
    {
        using var preset = new SetupReloadRig();
        preset.GoTo(SetupStep.Stage); // nur vorgewählt, nichts eingegeben
        await preset.ProvisionAsync("""{"refine":{"stage":"off"},"policy":{"lockSettings":true}}""");
        Assert.False(preset.Vm.InputDropped);

        using var rig = new SetupReloadRig();
        rig.Vm.Settings.Language = rig.Vm.Settings.Languages.Single(l => l.Value == "en");
        await rig.ProvisionAsync("""{"language":"fr","policy":{"lockSettings":true}}""");
        await rig.ProvisionAsync(Unrelated);
        Assert.True(rig.Vm.InputDropped);
    }

    [AvaloniaFact]
    public async Task A_locked_model_list_shows_the_removed_file_again_and_says_so()
    {
        using var rig = new SetupReloadRig(ModelLists.With("alt", "bleibt"));
        ModelLists.Remove(rig.Vm, "alt");

        await rig.ProvisionAsync("""
            {"policy":{"lockSettings":["offline.customModels"]}}
            """);

        Assert.Equal(["alt", "bleibt"], rig.Vm.Settings.Local.CustomModels.Select(m => m.Name));
        Assert.True(rig.Vm.InputDropped);
    }

    [AvaloniaFact]
    public async Task A_locked_ui_language_replaces_the_one_chosen_in_the_wizard()
    {
        using var rig = new SetupReloadRig();
        rig.Vm.Settings.UiLanguage = rig.Vm.Settings.UiLanguages.Single(l => l.Value == "en");

        await rig.ProvisionAsync("""{"desktop":{"uiLanguage":"de"},"policy":{"lockSettings":true}}""");

        Assert.Equal(("de", "de"), (rig.Vm.Settings.UiLanguage.Value, Loc.Instance.Language));
    }

    [AvaloniaFact]
    public async Task After_an_approval_the_ui_language_of_the_company_is_no_choice_of_the_user()
    {
        using var rig = new ManagementRig(uiThread: true);
        rig.Server.AutoApprove = true;
        rig.Server.Settings["desktop"] = new JsonObject { ["uiLanguage"] = "en" };
        var settings = new SettingsViewModel(rig.F.Controller, rig.Secrets, new FakeAccessChecker()) { Company = rig.Service };
        using var vm = new SetupViewModel(settings, new WhisperLoom.App.Setup.SetupState(rig.F.DataDir), new FakeAutostart(), null, null, true,
            "whisperloom toggle", rig.Service);
        (vm.Join!.Server, vm.Join.Code) = (FakeManagementServer.Url, FakeManagementServer.Code);
        await vm.Join.JoinCommand.ExecuteAsync(null);

        rig.Server.Settings["desktop"] = new JsonObject { ["uiLanguage"] = "de" };
        rig.Server.Settings["language"] = "fr";
        rig.Server.Levels["language"] = "fixed";
        await rig.Service.SyncAsync(CancellationToken.None);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(("de", "de"), (vm.Settings.UiLanguage.Value, Loc.Instance.Language));
    }

    [AvaloniaFact]
    public async Task An_old_hotkey_result_goes_with_the_old_working_copy()
    {
        using var f = new ControllerFixture();
        using var vm = new SetupViewModel(new SettingsViewModel(f.Controller, new MemorySecretStore(), new FakeAccessChecker()),
            new WhisperLoom.App.Setup.SetupState(f.DataDir), null, null, () => Task.FromResult<string?>("Ctrl+Alt+F9"), true, "whisperloom toggle");
        await vm.Hotkey.TestCommand.ExecuteAsync(null);
        Assert.NotEqual("", vm.Hotkey.Status); // „… keins deiner Tastenkürzel“, nach neuen Kürzeln evtl. falsch

        await f.Controller.ReloadSettingsAsync(SettingsMerge.FromJson(SettingsMerge.ToJson(f.Controller.Settings)));
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(("", false), (vm.Hotkey.Status, vm.Hotkey.Recognized));
    }

    [AvaloniaFact]
    public async Task A_running_key_check_still_reports_after_the_rebuild()
    {
        using var f = new ControllerFixture();
        var checker = new SlowChecker();
        var secrets = new MemorySecretStore();
        await secrets.SetAsync(SecretNames.Stt, "test-key-not-real-7", CancellationToken.None);
        using var vm = new SetupViewModel(new SettingsViewModel(f.Controller, secrets, checker), new WhisperLoom.App.Setup.SetupState(f.DataDir),
            null, null, null, true, "whisperloom toggle");
        var check = vm.Settings.SttKey.CheckCommand.ExecuteAsync(null);
        var checking = Loc.Instance["Access_Checking"]; // der Neuaufbau stellt auf die gespeicherte Sprache um („Wie System“)

        await f.Controller.ReloadSettingsAsync(SettingsMerge.FromJson(SettingsMerge.ToJson(f.Controller.Settings)));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(checking, vm.Settings.SttKey.Status);
        checker.Result.SetResult(new AccessResult(true, "Access_Ok", 200));
        await check;

        Assert.Equal(Loc.Instance["Access_Ok"] + " (HTTP 200)", vm.Settings.SttKey.Status);
    }

    /// <summary>Zugangsprüfung, die wartet, bis der Test <see cref="Result"/> setzt.</summary>
    private sealed class SlowChecker : IAccessChecker
    {
        public TaskCompletionSource<AccessResult> Result { get; } = new();

        public Task<AccessResult> CheckAsync(string providerId, string baseUrl, string? key, CancellationToken ct) => Result.Task;
    }
}
