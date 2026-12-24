using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Setup;
using WhisperLoom.App.Tests.Management;
using WhisperLoom.App.Tests.ModesUi;
using WhisperLoom.App.ViewModels;
using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Pipeline;
using static WhisperLoom.App.Tests.Setup.SetupUiTest;

namespace WhisperLoom.App.Tests.Setup;

/// <summary>
/// Kompass 01a27cef, Nachprüfung Befund 1: Das Key-Feld speichert sofort, den Server erst „Fertig“. Fällt der Server beim
/// Neuaufbau weg, darf der dafür gespeicherte Key keinen anderen Anbieter erreichen; eine abgelehnte Adresse, die der Nutzer
/// noch ändern kann, bleibt mit ihrem Fehler stehen.
/// </summary>
public sealed class SetupReloadKeyTest
{
    private const string Rejected = "http://server01:8000/v1"; // das Feld nimmt sie an, die Prüfung mit Richtlinie nicht
    private const string Private = "http://server01.local:8000/v1";
    private const string Mine = "https://stt.example.test/v1";
    private const string OpenAi = "https://api.openai.com/v1";
    private const string TypedKey = "test-key-not-real-1";
    private const string OldKey = "test-key-not-real-2";
    private const string Unrelated = """{"history":{"size":250}}""";
    private const string LockedLanguage = """{"language":"fr","policy":{"lockSettings":["language"]}}""";
    private const string StepGone = """{"engine":"offline","offline":{"model":"small"},"policy":{"lockSettings":true}}""";
    private const string OnlyOpenAi = """{"policy":{"allowedProviders":["openai"]}}""";
    private const string LockedProvider = """{"stt":{"providerId":"openai"},"policy":{"lockSettings":["stt.providerId"]}}""";

    public SetupReloadKeyTest() => Loc.Instance.SetLanguage("de");

    private static void Choose(SetupReloadRig rig, string provider, string url = "")
    {
        rig.GoTo(SetupStep.Recognition);
        rig.Vm.Settings.SttProvider = rig.Vm.Settings.SttProviders.Single(p => p.Value == provider);
        Dispatcher.UIThread.RunJobs();
        if (url.Length > 0)
        {
            rig.Vm.ServerUrl = url;
        }
    }

    private static Task SaveKeyAsync(SetupViewModel vm, string key)
    {
        vm.Settings.SttKey.ReplaceCommand.Execute(null);
        vm.Settings.SttKey.NewValue = key;
        return vm.Settings.SttKey.SaveKeyCommand.ExecuteAsync(null);
    }

    /// <summary>Wohin ein Diktat mit diesem Stand geht, und mit welchem Key.</summary>
    private static async Task<(string Url, string Key)> DictationAsync(WhisperLoomSettings saved, ISecretStore secrets)
    {
        var access = SettingsAccess.Stt(saved, await SettingsAccess.KeysAsync(secrets, CancellationToken.None, saved));
        return (access.BaseUrl, access.ApiKey);
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_rejected_address_stays_with_its_error_while_the_user_can_still_change_it(bool later)
    {
        using var rig = new SetupReloadRig();
        Choose(rig, ProviderCatalog.CustomId, Rejected);
        await SaveKeyAsync(rig.Vm, TypedKey);

        await rig.ProvisionAsync(LockedLanguage);

        Assert.Equal((ProviderCatalog.CustomId, Rejected, false), (rig.Vm.Settings.SttProvider.Value, rig.Vm.ServerUrl, rig.Vm.InputDropped));
        Assert.Equal(Loc.Instance["Validation_PublicHttp"], rig.Vm.ServerError);
        var close = later ? rig.Vm.LaterCommand : rig.Vm.FinishCommand;
        await close.ExecuteAsync(null);
        Assert.NotEqual("", rig.Vm.Status); // nichts gespeichert, der Grund steht da
        Assert.Equal((0, "openai"), (rig.Closed, rig.Store.Load().Stt.ProviderId));
        Assert.Equal(Loc.Instance["Validation_PublicHttp"], rig.Vm.ServerError); // sagt weiter, was zu ändern ist

        rig.Vm.ServerUrl = Private;
        await close.ExecuteAsync(null);

        Assert.Equal(("", 1), (rig.Vm.Status, rig.Closed));
        Assert.Equal((Private, TypedKey), await DictationAsync(rig.Store.Load(), rig.Secrets));
        Assert.Equal("fr", rig.Store.Load().Language);
    }

    [AvaloniaFact]
    public async Task The_error_of_a_rejected_address_goes_when_the_it_lifts_the_policy()
    {
        using var rig = new SetupReloadRig();
        Choose(rig, ProviderCatalog.CustomId, Rejected);
        await rig.ProvisionAsync(LockedLanguage);
        await rig.ProvisionAsync(Unrelated); // ohne Richtlinie, die alte gilt nicht mehr

        Assert.Equal((Rejected, ""), (rig.Vm.ServerUrl, rig.Vm.ServerError));
        Assert.Equal(Rejected, (await rig.FinishAsync()).Stt.BaseUrl);
    }

    [AvaloniaTheory]
    [InlineData("offline", false)]
    [InlineData("offline", true)]
    [InlineData("groq", false)]
    public async Task A_rejected_address_no_longer_shown_does_not_block_finish(string choice, bool later)
    {
        using var rig = new SetupReloadRig();
        Choose(rig, ProviderCatalog.CustomId, Rejected);
        await SaveKeyAsync(rig.Vm, TypedKey);
        await rig.ProvisionAsync(LockedLanguage);
        if (choice == "offline")
        {
            rig.Vm.Settings.Local.Engine = rig.Vm.Settings.Local.Engines.Single(e => e.Value == choice);
        }
        else
        {
            Choose(rig, choice);
        }

        await (later ? rig.Vm.LaterCommand : rig.Vm.FinishCommand).ExecuteAsync(null);

        Assert.Equal(("", 1), (rig.Vm.Status, rig.Closed));
        var saved = rig.Store.Load();
        Assert.Equal((choice == "offline" ? "offline" : "online", ""), (saved.Engine ?? "online", saved.Stt.BaseUrl));
        var (url, key) = await DictationAsync(saved, rig.Secrets);
        Assert.True(url.Length == 0 || key.Length == 0, url); // kein Ziel oder kein Key
    }

    [AvaloniaFact]
    public async Task A_corrected_address_keeps_its_key_after_a_finish_that_failed_later_on()
    {
        using var rig = new SetupReloadRig();
        var autostart = new FakeAutostart { FailWrites = true };
        using var vm = new SetupViewModel(new SettingsViewModel(rig.Host.Controller, rig.Secrets, new FakeAccessChecker()), new WhisperLoom.App.Setup.SetupState(rig.Data),
            autostart, null, null, true, "whisperloom toggle") { AutostartEnabled = true };
        vm.Settings.SttProvider = vm.Settings.SttProviders.Single(p => p.Value == ProviderCatalog.CustomId);
        vm.ServerUrl = Rejected;
        await SaveKeyAsync(vm, TypedKey);
        await rig.ProvisionAsync(LockedLanguage);
        vm.Settings.Local.Engine = vm.Settings.Local.Engines.Single(e => e.Value == "offline");
        await vm.FinishCommand.ExecuteAsync(null);
        Assert.Equal(Loc.Instance["Setup_AutostartError"], vm.Status); // gespeichert, aber noch offen

        autostart.FailWrites = false;
        vm.Settings.Local.Engine = vm.Settings.Local.Engines.Single(e => e.Value == "online");
        vm.ServerUrl = Private;
        await vm.FinishCommand.ExecuteAsync(null);

        Assert.Equal("", vm.Status);
        Assert.Equal((Private, TypedKey), await DictationAsync(rig.Store.Load(), rig.Secrets));
    }

    [AvaloniaFact]
    public async Task A_corrected_address_keeps_its_key_after_a_finish_that_could_not_save()
    {
        GatedStore? store = null;
        using var rig = new SetupReloadRig(store: s => store = new GatedStore(s));
        Choose(rig, ProviderCatalog.CustomId, Rejected);
        await SaveKeyAsync(rig.Vm, TypedKey);
        await rig.ProvisionAsync(LockedLanguage);
        rig.Vm.Settings.Local.Engine = rig.Vm.Settings.Local.Engines.Single(e => e.Value == "offline");
        store!.Broken = true;
        await rig.Vm.FinishCommand.ExecuteAsync(null);
        Assert.Equal((Loc.Instance["Key_StoreError"], 0), (rig.Vm.Status, rig.Closed)); // nichts gespeichert

        store.Broken = false;
        rig.Vm.Settings.Local.Engine = rig.Vm.Settings.Local.Engines.Single(e => e.Value == "online");
        rig.Vm.ServerUrl = Private;

        Assert.Equal((Private, TypedKey), await DictationAsync(await rig.FinishAsync(), rig.Secrets));
    }

    /// <summary>Gegenstück: Der Nutzer berichtigt nichts, im Feld steht wieder die alte Adresse. Dann gilt ihr alter Key.</summary>
    [AvaloniaFact]
    public async Task After_a_finish_that_could_not_save_the_old_address_keeps_its_old_key()
    {
        var before = new WhisperLoomSettings();
        (before.Stt.ProviderId, before.Stt.BaseUrl) = (ProviderCatalog.CustomId, Mine);
        GatedStore? store = null;
        using var rig = new SetupReloadRig(before, s => store = new GatedStore(s));
        rig.Secrets.Values[SecretNames.Stt] = OldKey;
        Choose(rig, ProviderCatalog.CustomId, Rejected);
        await SaveKeyAsync(rig.Vm, TypedKey);
        await rig.ProvisionAsync(LockedLanguage);
        rig.Vm.Settings.Local.Engine = rig.Vm.Settings.Local.Engines.Single(e => e.Value == "offline");
        store!.Broken = true;
        await rig.Vm.FinishCommand.ExecuteAsync(null);
        Assert.Equal((Loc.Instance["Key_StoreError"], 0), (rig.Vm.Status, rig.Closed));

        store.Broken = false;
        rig.Vm.Settings.Local.Engine = rig.Vm.Settings.Local.Engines.Single(e => e.Value == "online");
        Assert.Equal(Mine, rig.Vm.ServerUrl);

        Assert.Equal((Mine, OldKey), await DictationAsync(await rig.FinishAsync(), rig.Secrets));
    }

    [AvaloniaFact]
    public async Task The_error_of_a_rejected_address_stays_when_the_field_is_only_visited()
    {
        using var rig = new SetupReloadRig();
        var window = Show(rig.Vm);
        Choose(rig, ProviderCatalog.CustomId, Rejected);
        await rig.ProvisionAsync(LockedLanguage);

        Named<TextBox>(window, "ServerUrlBox").Focus();
        Named<TextBox>(window, "ServerModelBox").Focus();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(Loc.Instance["Validation_PublicHttp"], rig.Vm.ServerError);
        window.Close();
    }

    [AvaloniaFact]
    public async Task Typing_a_private_address_goes_on_when_its_start_alone_would_be_rejected()
    {
        using var rig = new SetupReloadRig();
        var window = Show(rig.Vm);
        Choose(rig, ProviderCatalog.CustomId);
        var box = Named<TextBox>(window, "ServerUrlBox");
        ModesUiKit.Type(window, box, "http://nas"); // gilt schon als Adresse, aber nicht als private

        await rig.ProvisionAsync(LockedLanguage);
        ModesUiKit.Settle(window);
        Avalonia.Headless.HeadlessWindowExtensions.KeyTextInput(window, ".local:8000/v1");
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("http://nas.local:8000/v1", box.Text);
        Assert.Equal("http://nas.local:8000/v1", (await rig.FinishAsync(box)).Stt.BaseUrl);
    }

    [AvaloniaTheory]
    [InlineData(ProviderCatalog.CustomId, Rejected, StepGone)]
    [InlineData(ProviderCatalog.CustomId, Mine, OnlyOpenAi)]
    [InlineData(ProviderCatalog.CustomId, Mine, LockedProvider)]
    [InlineData("groq", "", OnlyOpenAi)]
    [InlineData("groq", "", LockedProvider)]
    public async Task A_key_saved_for_a_server_that_falls_away_reaches_no_other_provider(string provider, string url, string json)
    {
        using var rig = new SetupReloadRig();
        Choose(rig, provider, url);
        await SaveKeyAsync(rig.Vm, TypedKey);

        await rig.ProvisionAsync(Unrelated); // gleicher Server: der Key bleibt, und der Assistent weiß noch von ihm
        Assert.True(rig.Vm.Settings.SttKey.IsSet);
        await rig.ProvisionAsync(json);

        Assert.True(rig.Vm.InputDropped);
        Assert.False(rig.Vm.Settings.SttKey.IsSet);
        Assert.Equal((OpenAi, ""), await DictationAsync(await rig.FinishAsync(), rig.Secrets));
    }

    [AvaloniaTheory]
    [InlineData(Rejected, StepGone)]
    [InlineData(Mine, OnlyOpenAi)]
    [InlineData(Mine, LockedProvider)]
    public async Task A_key_stored_before_the_wizard_stays(string url, string json)
    {
        using var rig = new SetupReloadRig();
        rig.Secrets.Values[SecretNames.Stt] = OldKey;
        Choose(rig, ProviderCatalog.CustomId, url);

        await rig.ProvisionAsync(json);

        Assert.Equal((OpenAi, OldKey), await DictationAsync(await rig.FinishAsync(), rig.Secrets));
    }

    [AvaloniaFact]
    public async Task A_key_replaced_in_the_wizard_comes_back_for_the_provider_it_was_stored_for()
    {
        using var rig = new SetupReloadRig();
        rig.Secrets.Values[SecretNames.Stt] = OldKey;
        Choose(rig, ProviderCatalog.CustomId, Mine);
        await SaveKeyAsync(rig.Vm, "test-key-not-real-3"); // vertippt, gleich noch einmal
        await SaveKeyAsync(rig.Vm, TypedKey);

        await rig.ProvisionAsync(OnlyOpenAi);

        Assert.Equal((OpenAi, OldKey), await DictationAsync(await rig.FinishAsync(), rig.Secrets));
    }

    [AvaloniaFact]
    public async Task A_key_from_before_does_not_come_back_for_another_provider()
    {
        using var rig = new SetupReloadRig();
        rig.Secrets.Values[SecretNames.Stt] = OldKey; // für OpenAI
        Choose(rig, ProviderCatalog.CustomId, Mine);
        await SaveKeyAsync(rig.Vm, TypedKey);
        var beside = new SettingsViewModel(rig.Host.Controller, rig.Secrets, new FakeAccessChecker()) { AutoSave = true }; // Einstellungsfenster
        beside.SttProvider = beside.SttProviders.Single(p => p.Value == "groq");
        await beside.Pending;

        await rig.ProvisionAsync("""{"policy":{"allowedProviders":["groq","openai"]}}""");
        var saved = await rig.FinishAsync();

        Assert.Equal(("groq", ""), (saved.Stt.ProviderId, (await DictationAsync(saved, rig.Secrets)).Key));
    }

    [AvaloniaTheory]
    [InlineData(true, LockedLanguage)] // offline gewählt: Der Schritt ist da, das Adressfeld nicht
    [InlineData(false, """{"engine":"online","stt":{"providerId":"custom"},"policy":{"lockSettings":["engine","stt.providerId","secrets.stt"]}}""")]
    public async Task A_rejected_address_whose_field_is_gone_falls_away_with_its_key(bool offline, string json)
    {
        using var rig = new SetupReloadRig();
        Choose(rig, ProviderCatalog.CustomId, Rejected);
        await SaveKeyAsync(rig.Vm, TypedKey);
        if (offline)
        {
            rig.Vm.Settings.Local.Engine = rig.Vm.Settings.Local.Engines.Single(e => e.Value == "offline");
        }

        await rig.ProvisionAsync(json);

        Assert.True(rig.Vm.InputDropped);
        var saved = await rig.FinishAsync();
        Assert.Equal("", saved.Stt.BaseUrl);
        var (url, key) = await DictationAsync(saved, rig.Secrets);
        Assert.True(url.Length == 0 || key.Length == 0, url);
    }

    [AvaloniaFact]
    public async Task A_key_the_it_brings_along_is_not_taken_back()
    {
        using var rig = new SetupReloadRig();
        Choose(rig, ProviderCatalog.CustomId, Mine);
        await SaveKeyAsync(rig.Vm, TypedKey);

        await rig.ProvisionAsync("""{"stt":{"providerId":"openai"},"secrets":{"openai":"test-key-not-real-4"},"policy":{"lockSettings":true}}""");

        Assert.Equal((OpenAi, "test-key-not-real-4"), await DictationAsync(await rig.FinishAsync(), rig.Secrets));
    }

    [AvaloniaFact]
    public async Task A_key_saved_for_the_provider_that_applies_again_stays()
    {
        using var rig = new SetupReloadRig();
        rig.GoTo(SetupStep.Recognition);
        await SaveKeyAsync(rig.Vm, TypedKey); // für OpenAI, danach erst der eigene Server
        Choose(rig, ProviderCatalog.CustomId, Mine);

        await rig.ProvisionAsync(OnlyOpenAi);

        Assert.Equal((OpenAi, TypedKey), await DictationAsync(await rig.FinishAsync(), rig.Secrets));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Finish_before_the_queued_rebuild_ran_leaves_no_key_for_another_provider(bool later)
    {
        using var rig = new SetupReloadRig();
        Choose(rig, "groq");
        await SaveKeyAsync(rig.Vm, TypedKey);

        await rig.QueueAsync("provision", LockedProvider);
        await (later ? rig.Vm.LaterCommand : rig.Vm.FinishCommand).ExecuteAsync(null);

        Assert.Equal((OpenAi, ""), await DictationAsync(rig.Store.Load(), rig.Secrets));
    }

    [AvaloniaFact]
    public async Task A_key_still_being_saved_during_the_rebuild_is_taken_back_too()
    {
        var gate = new TaskCompletionSource();
        GatedStore? store = null;
        using var rig = new SetupReloadRig(store: s => store = new GatedStore(s));
        Choose(rig, "groq");
        store!.BeforeGet = () => gate.Task;
        var saving = SaveKeyAsync(rig.Vm, TypedKey);
        Assert.False(saving.IsCompleted);

        await rig.ProvisionAsync(OnlyOpenAi);
        gate.SetResult();
        await saving;
        Dispatcher.UIThread.RunJobs();

        Assert.False(rig.Secrets.Values.ContainsKey(SecretNames.Stt)); // schon jetzt, nicht erst mit „Fertig“
        Assert.False(rig.Vm.Settings.SttKey.Slot.IsHeld);
        Assert.True(rig.Vm.InputDropped);
        Assert.NotEqual(Loc.Instance["Key_Held"], rig.Vm.Settings.SttKey.Status);
        Assert.Equal((OpenAi, ""), await DictationAsync(await rig.FinishAsync(), rig.Secrets));
    }

    /// <summary>„Key speichern“ liest noch die Ablage (Secret Service), da kommt ein reload, der mit dem Server nichts zu tun hat.</summary>
    [AvaloniaTheory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(1, true)] // „Fertig“, bevor die Ablage antwortet
    public async Task A_key_still_being_saved_during_an_unrelated_rebuild_arrives_with_its_server(int reloads, bool finishFirst)
    {
        var gate = new TaskCompletionSource();
        GatedStore? store = null;
        using var rig = new SetupReloadRig(store: s => store = new GatedStore(s));
        Choose(rig, "groq");
        store!.BeforeGet = () => gate.Task;
        var saving = SaveKeyAsync(rig.Vm, TypedKey);
        Assert.False(saving.IsCompleted);

        for (var i = 0; i < reloads; i++)
        {
            await rig.ProvisionAsync(Unrelated);
        }
        var finishing = finishFirst ? rig.FinishAsync() : null;
        gate.SetResult();
        await saving;
        if (finishing is null)
        {
            for (var i = 0; i < 20 && !rig.Vm.Settings.SttKey.Slot.IsHeld; i++)
            {
                Dispatcher.UIThread.RunJobs();
                await Task.Yield();
            }
            Assert.True(rig.Vm.Settings.SttKey.Slot.IsHeld);
            Assert.False(rig.Vm.InputDropped);
        }

        var saved = await (finishing ?? rig.FinishAsync());
        Assert.Equal((ProviderCatalog.Find("groq")!.BaseUrl, TypedKey), await DictationAsync(saved, rig.Secrets));
    }

    [AvaloniaFact]
    public async Task An_unreachable_key_store_is_reported_and_does_not_hold_up_finish_when_the_key_only_waited()
    {
        GatedStore? store = null;
        using var rig = new SetupReloadRig(store: s => store = new GatedStore(s));
        Choose(rig, "groq");
        await SaveKeyAsync(rig.Vm, TypedKey);
        store!.Broken = true;

        await rig.ProvisionAsync(OnlyOpenAi);
        Assert.Equal(Loc.Instance["Key_StoreError"], rig.Vm.Settings.SttKey.Status);

        // Der Key für Groq lag nie in der Ablage: Es gibt nichts zurückzunehmen.
        Assert.Equal((OpenAi, ""), await DictationAsync(await rig.FinishAsync(), rig.Secrets));
    }

    [AvaloniaFact]
    public async Task Joining_a_company_does_not_hand_the_key_of_the_typed_server_to_openai()
    {
        using var rig = new ManagementRig(uiThread: true);
        rig.Server.AutoApprove = true;
        rig.Server.KeyMode = "distribute"; // ohne Proxy: die Erkennung bleibt dem Nutzer
        rig.Server.Settings["language"] = "fr";
        var settings = new SettingsViewModel(rig.F.Controller, rig.Secrets, new FakeAccessChecker()) { Company = rig.Service };
        using var vm = new SetupViewModel(settings, new WhisperLoom.App.Setup.SetupState(rig.F.DataDir), new FakeAutostart(), null, null, true,
            "whisperloom toggle", rig.Service);
        vm.Settings.SttProvider = vm.Settings.SttProviders.Single(p => p.Value == ProviderCatalog.CustomId);
        vm.ServerUrl = Mine;
        await SaveKeyAsync(vm, TypedKey);

        (vm.Join!.Server, vm.Join.Code) = (FakeManagementServer.Url, FakeManagementServer.Code);
        await vm.Join.JoinCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(("openai", "fr"), (rig.Settings.Stt.ProviderId, rig.Settings.Language)); // freigegeben, der Server ist weg
        Assert.Equal((OpenAi, ""), await DictationAsync(rig.Settings, rig.Secrets));
    }

    /// <summary>Key-Ablage, die auf Wunsch erst später antwortet oder nicht erreichbar ist.</summary>
    private sealed class GatedStore(MemorySecretStore inner) : ISecretStore
    {
        public Func<Task> BeforeGet { get; set; } = () => Task.CompletedTask;

        public bool Broken { get; set; }

        public string Kind => inner.Kind;

        public async Task<string?> GetAsync(string name, CancellationToken ct)
        {
            await BeforeGet();
            return await Reachable().GetAsync(name, ct);
        }

        public Task SetAsync(string name, string value, CancellationToken ct) => Reachable().SetAsync(name, value, ct);

        public Task DeleteAsync(string name, CancellationToken ct) => Reachable().DeleteAsync(name, ct);

        private MemorySecretStore Reachable() => Broken ? throw new IOException("Key-Ablage nicht erreichbar") : inner;
    }
}
