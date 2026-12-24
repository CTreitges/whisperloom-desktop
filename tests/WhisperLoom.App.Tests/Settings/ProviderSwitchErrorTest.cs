using Avalonia.Headless.XUnit;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;
using WhisperLoom.App.ViewModels;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.Settings;

/// <summary>
/// WL-SCHLUESSELZIEL, Fehlerfälle: Einstellungen und Key liegen an zwei Orten. Scheitert einer oder überholt eine Aktion die
/// andere, darf nie ein Key beim falschen Anbieter liegen und keiner still verloren gehen.
/// </summary>
public sealed class ProviderSwitchErrorTest
{
    private const string ServerKey = "test-key-not-real-221";
    private const string CloudKey = "test-key-not-real-222";
    private const string Server = "https://stt.example.test/v1";

    /// <summary>Ablage, die langsam antwortet (Secret Service) und deren Schreiben oder Löschen scheitern kann.</summary>
    private sealed class UnsteadyStore : ISecretStore
    {
        public Dictionary<string, string> Values { get; } = [];
        public bool FailSet { get; set; }
        public bool FailDelete { get; set; }
        public string Kind => "Test";

        public async Task<string?> GetAsync(string name, CancellationToken ct)
        {
            await Task.Delay(5, ct);
            return Values.GetValueOrDefault(name);
        }

        public async Task SetAsync(string name, string value, CancellationToken ct)
        {
            await Task.Delay(20, ct);
            Values[name] = FailSet ? throw new IOException("Test: Ablage weg") : value;
        }

        public async Task DeleteAsync(string name, CancellationToken ct)
        {
            await Task.Delay(5, ct);
            _ = FailDelete ? throw new IOException("Test: Ablage weg") : Values.Remove(name);
        }
    }

    private static WhisperLoomSettings OwnServer()
    {
        var s = new WhisperLoomSettings();
        (s.Stt.ProviderId, s.Stt.BaseUrl) = ("custom", Server);
        return s;
    }

    private static void Choose(SettingsViewModel vm, string providerId) =>
        vm.SttProvider = vm.SttProviders.Single(c => c.Value == providerId);

    private static Task TypeKey(SettingsViewModel vm, string key)
    {
        vm.SttKey.ReplaceCommand.Execute(null);
        vm.SttKey.NewValue = key;
        return vm.SttKey.SaveKeyCommand.ExecuteAsync(null);
    }

    private static async Task<(SettingsViewModel Vm, UnsteadyStore Store)> Open(DictationController controller)
    {
        Loc.Instance.SetLanguage("de");
        var store = new UnsteadyStore();
        store.Values[SecretNames.Stt] = ServerKey;
        var vm = new SettingsViewModel(controller, store, new FakeAccessChecker()) { AutoSave = true };
        await vm.LoadKeysAsync();
        return (vm, store);
    }

    [AvaloniaFact]
    public async Task A_failed_save_keeps_the_old_server_and_its_key_and_the_next_one_completes_the_switch()
    {
        using var f = new ControllerFixture();
        var fail = true;
        var controller = new DictationController(f.Recorder, f.Pipeline, f.Sink, f.History, f.Log, OwnServer(),
            _ => { if (fail) throw new IOException("disk full"); }, () => f.Now);
        var (vm, store) = await Open(controller);

        Choose(vm, "openai");
        await vm.Pending;
        Assert.Equal(Loc.Instance["Settings.SaveFailed"], vm.SaveStatus);
        Assert.Equal("custom", controller.Settings.Stt.ProviderId);
        Assert.Equal(ServerKey, store.Values[SecretNames.Stt]);

        await TypeKey(vm, CloudKey); // gespeichert gilt noch der eigene Server: der neue Key darf nicht dorthin
        Assert.Equal(ServerKey, store.Values[SecretNames.Stt]);
        Assert.Equal(Loc.Instance["Key_Held"], vm.SttKey.Status);
        Assert.Equal(Loc.Instance["Key_State_Held"], vm.SttKey.StateText);

        fail = false;
        vm.Language = vm.Languages.Single(c => c.Value == "en");
        await vm.Pending;
        Assert.Equal(("openai", ""), (controller.Settings.Stt.ProviderId, controller.Settings.Stt.BaseUrl));
        Assert.Equal(CloudKey, store.Values[SecretNames.Stt]);
        Assert.Equal(Loc.Instance["Key_State_Set"], vm.SttKey.StateText);
    }

    [AvaloniaFact]
    public async Task If_the_old_key_cannot_be_removed_the_switch_is_not_saved()
    {
        using var f = new ControllerFixture(OwnServer());
        var (vm, store) = await Open(f.Controller);
        store.FailDelete = true;

        Choose(vm, "openai");
        await vm.Pending;

        Assert.Equal("custom", f.Controller.Settings.Stt.ProviderId);
        Assert.Equal(Loc.Instance["Key_StoreError"], vm.SaveStatus);
        Assert.False(vm.SttKey.IsSet);
    }

    [AvaloniaFact]
    public async Task If_the_new_key_cannot_be_stored_the_window_says_so_and_retries_with_the_next_save()
    {
        using var f = new ControllerFixture(OwnServer());
        var (vm, store) = await Open(f.Controller);
        vm.AutoSave = false; // wie der Assistent: Key wartet auf „Fertig“
        Choose(vm, "openai");
        await TypeKey(vm, CloudKey);
        store.FailSet = true;

        await vm.Save();
        Assert.Equal(Loc.Instance["Key_StoreError"], vm.SaveStatus);
        Assert.Empty(store.Values);

        store.FailSet = false;
        await vm.Save();
        Assert.Equal(Loc.Instance["Settings_Saved"], vm.SaveStatus);
        Assert.Equal(CloudKey, store.Values[SecretNames.Stt]);
    }

    /// <summary>Key speichern und sofort wechseln: Das langsame Schreiben darf nicht nach dem Wechsel ankommen.</summary>
    [AvaloniaFact]
    public async Task A_slow_store_never_leaves_a_key_with_the_next_provider()
    {
        using var f = new ControllerFixture(OwnServer());
        var (vm, store) = await Open(f.Controller);

        var saving = TypeKey(vm, "test-key-not-real-223");
        Choose(vm, "openai");
        await saving;
        await vm.Pending;
        Assert.Equal("openai", f.Controller.Settings.Stt.ProviderId);
        Assert.Empty(store.Values);

        var deleting = vm.SttKey.DeleteCommand.ExecuteAsync(null); // nichts da; ein Fehler der Ablage hält das Speichern nicht an
        Choose(vm, "custom");
        await deleting;
        await vm.Pending;
        Assert.Equal("test-key-not-real-223", store.Values[SecretNames.Stt]);
    }

    /// <summary>„Löschen“ läuft noch, da wechselt der Nutzer: „Rückgängig“ gäbe den alten Key dem neuen Anbieter.</summary>
    [AvaloniaFact]
    public async Task Switching_while_a_delete_runs_offers_no_undo_for_the_new_provider()
    {
        using var f = new ControllerFixture(OwnServer());
        var (vm, store) = await Open(f.Controller);

        var deleting = vm.SttKey.DeleteCommand.ExecuteAsync(null);
        Choose(vm, "openai");
        await deleting;
        await vm.Pending;
        Assert.False(vm.SttKey.CanUndo);
        await vm.SttKey.UndoCommand.ExecuteAsync(null);

        Assert.Empty(store.Values);
    }

    /// <summary>Speichern und Key-Zugriffe laufen in einer Reihe: Ein unerwarteter Fehler darf die späteren nicht mitreißen.</summary>
    [AvaloniaFact]
    public async Task An_unexpected_error_does_not_stop_later_saves()
    {
        using var f = new ControllerFixture();
        var fail = true;
        var controller = new DictationController(f.Recorder, f.Pipeline, f.Sink, f.History, f.Log, OwnServer(),
            _ => { if (fail) throw new InvalidOperationException("Test: unerwartet"); }, () => f.Now);
        var (vm, store) = await Open(controller);
        vm.Language = vm.Languages.Single(c => c.Value == "en");
        await Assert.ThrowsAsync<InvalidOperationException>(() => vm.Pending);

        fail = false;
        await TypeKey(vm, CloudKey);
        Assert.Equal(CloudKey, store.Values[SecretNames.Stt]);
        vm.PromptEnabled = !vm.PromptEnabled;
        await vm.Pending;
        Assert.Equal("en", controller.Settings.Language);
    }

    [AvaloniaFact]
    public async Task A_store_error_in_the_key_field_does_not_stop_later_saves()
    {
        using var f = new ControllerFixture(OwnServer());
        var (vm, store) = await Open(f.Controller);
        store.FailSet = true;
        await TypeKey(vm, CloudKey);
        Assert.Equal(Loc.Instance["Key_StoreError"], vm.SttKey.Status);

        vm.Language = vm.Languages.Single(c => c.Value == "en");
        await vm.Pending;

        Assert.Equal("en", f.Controller.Settings.Language);
    }
}
