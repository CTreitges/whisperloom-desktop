using Avalonia.Headless.XUnit;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;
using WhisperLoom.App.ViewModels;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.Settings;

/// <summary>
/// Kompass 01a2a75e, Punkte 22 und 26: Während die Key-Ablage noch antwortet (Secret Service), ändert sich das gespeicherte Ziel
/// oder der wartende Key. Die Antwort gilt dann nicht mehr für das, was der Nutzer angeklickt hat.
/// </summary>
public sealed class KeyTargetRaceTest
{
    private const string KeyA = "test-key-not-real-501";
    private const string KeyB = "test-key-not-real-502";
    private const string KeyC = "test-key-not-real-503";
    private const string ServerA = "https://a.example.test/v1";
    private const string ServerB = "https://b.example.test/v1";
    private const string ServerC = "https://c.example.test/v1";

    public KeyTargetRaceTest() => Loc.Instance.SetLanguage("de");

    private static WhisperLoomSettings With(string address) => new() { Stt = { ProviderId = "custom", BaseUrl = address } };

    /// <summary>Gespeichert ist Server A.</summary>
    private static async Task<SettingsViewModel> OpenAsync(ControllerFixture f, SlowStore store, IAccessChecker? checker = null, bool autoSave = false)
    {
        var vm = new SettingsViewModel(f.Controller, store, checker ?? new FakeAccessChecker()) { AutoSave = autoSave };
        await vm.LoadKeysAsync();
        return vm;
    }

    /// <summary>Abgleich oder Befehl: Server C samt seinem Key ist gespeichert.</summary>
    private static async Task FromOutsideAsync(ControllerFixture f, SlowStore store)
    {
        await f.Controller.ApplySettingsAsync(With(ServerC));
        store.Values[SecretNames.Stt] = KeyC;
    }

    [AvaloniaFact]
    public async Task A_deletion_does_not_hit_a_key_that_arrives_while_it_runs()
    {
        using var f = new ControllerFixture(With(ServerA));
        var store = new SlowStore { Values = { [SecretNames.Stt] = KeyA } };
        var vm = await OpenAsync(f, store);
        var gate = store.Hold();
        var deleting = vm.SttKey.DeleteCommand.ExecuteAsync(null);
        Assert.False(deleting.IsCompleted);

        await FromOutsideAsync(f, store);
        gate.SetResult();
        await deleting;

        Assert.Equal(KeyC, store.Values[SecretNames.Stt]);
        Assert.False(vm.SttKey.CanUndo); // es gibt nichts zurückzulegen
    }

    /// <summary>Gegenstück: Die neue Adresse hat der Nutzer selbst eingetragen, sie wird vor dem Löschen noch gespeichert.</summary>
    [AvaloniaTheory]
    [InlineData(ServerB)]
    [InlineData(ServerC)] // nach dem Klick noch eine andere: Das wartende Speichern nimmt gleich diese
    public async Task A_deletion_still_counts_when_the_users_own_address_is_saved_first(string last)
    {
        using var f = new ControllerFixture(With(ServerA));
        var store = new SlowStore { Values = { [SecretNames.Stt] = KeyA } };
        var vm = await OpenAsync(f, store, autoSave: true);
        var gate = store.Hold();
        var checking = vm.SttKey.CheckCommand.ExecuteAsync(null); // hält die Reihe auf
        vm.SttBaseUrl = ServerB;
        var deleting = vm.SttKey.DeleteCommand.ExecuteAsync(null);
        vm.SttBaseUrl = last;
        Assert.Equal(ServerA, f.Controller.Settings.Stt.BaseUrl);

        gate.SetResult();
        await Task.WhenAll(checking, deleting);
        await vm.Pending;

        Assert.Equal(last, f.Controller.Settings.Stt.BaseUrl);
        Assert.Empty(store.Values);
    }

    [AvaloniaFact]
    public async Task A_check_does_not_send_a_key_that_arrives_while_it_runs()
    {
        using var f = new ControllerFixture(With(ServerA));
        var store = new SlowStore { Values = { [SecretNames.Stt] = KeyA } };
        var checker = new KeyChecker();
        var vm = await OpenAsync(f, store, checker);
        vm.SttBaseUrl = ServerB;
        var gate = store.Hold();
        var checking = vm.SttKey.CheckCommand.ExecuteAsync(null);
        Assert.False(checking.IsCompleted);

        await FromOutsideAsync(f, store);
        gate.SetResult();
        await checking;

        Assert.Equal((ServerB, null), checker.Sent);
    }

    /// <summary>Das Einlesen begann vor dem Speichern und endet danach: Der wartende Key bleibt zu sehen.</summary>
    [AvaloniaFact]
    public async Task An_older_read_does_not_hide_a_waiting_key()
    {
        using var f = new ControllerFixture(With(ServerA));
        var store = new SlowStore();
        var vm = await OpenAsync(f, store);
        vm.SttBaseUrl = ServerB;
        var gate = store.Hold();
        var reading = vm.SttKey.LoadAsync();
        Assert.False(reading.IsCompleted);

        vm.SttKey.ReplaceCommand.Execute(null);
        vm.SttKey.NewValue = KeyB;
        await vm.SttKey.SaveKeyCommand.ExecuteAsync(null);
        gate.SetResult();
        await reading;

        Assert.Equal((true, Loc.Instance["Key_State_Held"]), (vm.SttKey.IsSet, vm.SttKey.StateText));
    }

    private sealed class KeyChecker : IAccessChecker
    {
        public (string BaseUrl, string? Key)? Sent { get; private set; }

        public Task<AccessResult> CheckAsync(string providerId, string baseUrl, string? key, CancellationToken ct)
        {
            Sent = (baseUrl, key);
            return Task.FromResult(new AccessResult(true, "Access_Ok", 200));
        }
    }

    /// <summary>Key-Ablage, deren Lesen auf Wunsch erst später antwortet.</summary>
    private sealed class SlowStore : ISecretStore
    {
        private Task _answer = Task.CompletedTask;

        public Dictionary<string, string> Values { get; } = [];

        public string Kind => "Test";

        public TaskCompletionSource Hold()
        {
            var gate = new TaskCompletionSource();
            _answer = gate.Task;
            return gate;
        }

        public async Task<string?> GetAsync(string name, CancellationToken ct)
        {
            await _answer;
            return Values.GetValueOrDefault(name);
        }

        public Task SetAsync(string name, string value, CancellationToken ct)
        {
            Values[name] = value;
            return Task.CompletedTask;
        }

        public Task DeleteAsync(string name, CancellationToken ct)
        {
            Values.Remove(name);
            return Task.CompletedTask;
        }
    }
}
