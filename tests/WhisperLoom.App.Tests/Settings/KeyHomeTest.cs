using Avalonia.Headless.XUnit;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Management;
using WhisperLoom.App.Services;
using WhisperLoom.App.ViewModels;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Tests.Settings;

/// <summary>
/// FIX-KEYSLOT, Prüferrunde: Ein Key in der Ablage gehört zu dem Ziel, mit dem er gespeichert wurde. „Rückgängig“, eine
/// Adressänderung und „Verbindung testen“ bringen einen Key, der bei offenem Fenster von außen kam, nicht an die gezeigte Adresse.
/// </summary>
public sealed class KeyHomeTest
{
    private const string KeyA = "test-key-not-real-271";
    private const string KeyB = "test-key-not-real-272";
    private const string KeyC = "test-key-not-real-273";
    private const string ServerA = "https://a.example.test/v1";
    private const string ServerA2 = "https://a.example.test/v2";
    private const string ServerB = "https://b.example.test/v1";
    private const string ServerC = "https://c.example.test/v1";
    private const string OpenAi = "https://api.openai.com/v1";

    private static readonly AccessSlot Stt = new(SecretNames.Stt);
    private static readonly AccessSlot Llm = new(SecretNames.Llm);

    /// <summary>Ablage, deren Löschen scheitern und deren Lesen warten kann (Secret Service).</summary>
    private sealed class GatedStore : ISecretStore
    {
        public Dictionary<string, string> Values { get; } = new() { [SecretNames.Stt] = KeyA };
        public bool FailDelete { get; set; }
        public TaskCompletionSource? Gate { get; set; }
        public string Kind => "Test";

        public async Task<string?> GetAsync(string name, CancellationToken ct)
        {
            await (Gate?.Task ?? Task.CompletedTask);
            return Values.GetValueOrDefault(name);
        }

        public Task SetAsync(string name, string value, CancellationToken ct)
        {
            Values[name] = value;
            return Task.CompletedTask;
        }

        public Task DeleteAsync(string name, CancellationToken ct)
        {
            _ = FailDelete ? throw new IOException("Test: Ablage weg") : Values.Remove(name);
            return Task.CompletedTask;
        }
    }

    private static async Task<SettingsViewModel> Open(DictationController controller, ISecretStore store, bool autoSave, IAccessChecker? checker = null)
    {
        Loc.Instance.SetLanguage("de");
        var vm = new SettingsViewModel(controller, store, checker ?? new FakeAccessChecker()) { AutoSave = autoSave };
        await vm.LoadKeysAsync();
        return vm;
    }

    private static Task TypeKey(KeyFieldViewModel field, string key)
    {
        field.ReplaceCommand.Execute(null);
        field.NewValue = key;
        return field.SaveKeyCommand.ExecuteAsync(null);
    }

    private static MemorySecretStore Store(string key) => new() { Values = { [SecretNames.Stt] = key } };

    private static async Task FromOutside(ControllerFixture f, MemorySecretStore store)
    {
        await f.Controller.ApplySettingsAsync(Stt.Saved("custom", ServerC));
        store.Values[SecretNames.Stt] = KeyC;
    }

    /// <summary>Einstellungsfenster mit Server B, dessen Speichern scheitert, solange <c>Fail</c> gilt; gespeichert ist Server A.</summary>
    private sealed class UnsavedWindow : IDisposable
    {
        private readonly ControllerFixture _f = new();

        public bool Fail { get; set; } = true;
        public DictationController Controller { get; }
        public SettingsViewModel Vm { get; private set; } = null!;

        public UnsavedWindow(WhisperLoomSettings settings) => Controller = new DictationController(_f.Recorder, _f.Pipeline, _f.Sink, _f.History,
            _f.Log, settings, _ => { if (Fail) throw new IOException("Test: Datei gesperrt"); }, () => _f.Now);

        public async Task<UnsavedWindow> OpenAsync(ISecretStore store, string address)
        {
            Vm = await Open(Controller, store, autoSave: true);
            Vm.SttBaseUrl = address;
            await Vm.Pending;
            Assert.Equal(Loc.Instance["Settings.SaveFailed"], Vm.SaveStatus);
            return this;
        }

        public void Dispose() => _f.Dispose();
    }

    private static async Task ChangeLanguage(SettingsViewModel vm)
    {
        vm.Language = vm.Languages.Single(c => c.Value == "en");
        await vm.Pending;
    }

    /// <summary>Befund 1: Im Assistenten war die Löschung nur vorgemerkt. „Rückgängig“ nimmt sie zurück und schiebt Key C nicht zu Server A.</summary>
    [AvaloniaFact]
    public async Task Undo_in_the_setup_leaves_a_key_from_outside_with_its_server()
    {
        using var f = new ControllerFixture(Stt.Saved("custom", ServerA));
        var store = Store(KeyA);
        var vm = await Open(f.Controller, store, autoSave: false);
        await FromOutside(f, store);

        await vm.SttKey.DeleteCommand.ExecuteAsync(null);
        await vm.SttKey.UndoCommand.ExecuteAsync(null);
        await vm.Save();

        Assert.Equal((ServerC, KeyC), await Stt.TargetAsync(f.Controller.Settings, store));
    }

    [AvaloniaFact]
    public async Task Undo_in_the_setup_shows_the_stored_key_as_before()
    {
        using var f = new ControllerFixture(Stt.Saved("custom", ServerA));
        var store = Store(KeyA);
        var vm = await Open(f.Controller, store, autoSave: false);
        vm.SttBaseUrl = ServerB;
        await vm.SttKey.DeleteCommand.ExecuteAsync(null);

        await vm.SttKey.UndoCommand.ExecuteAsync(null);

        Assert.Equal((Loc.Instance["Key_Restored"], Loc.Instance["Key_State_Set"]), (vm.SttKey.Status, vm.SttKey.StateText));
        await vm.Save();
        Assert.Equal((ServerB, KeyA), await Stt.TargetAsync(f.Controller.Settings, store)); // wie ohne „Löschen“
    }

    /// <summary>Befund 2: „Löschen“, Adresse ändern, „Rückgängig“: Key C ging an die neue Adresse von Server A.</summary>
    [AvaloniaFact]
    public async Task Undo_ends_with_a_new_address()
    {
        using var f = new ControllerFixture(Stt.Saved("custom", ServerA));
        var store = Store(KeyA);
        var vm = await Open(f.Controller, store, autoSave: true);
        await FromOutside(f, store);
        await vm.SttKey.DeleteCommand.ExecuteAsync(null);

        vm.SttBaseUrl = ServerA2;
        await vm.Pending;
        Assert.False(vm.SttKey.CanUndo);
        await vm.SttKey.UndoCommand.ExecuteAsync(null);

        Assert.Equal((ServerA2, ""), await Stt.TargetAsync(f.Controller.Settings, store));
    }

    /// <summary>Befund 3: Schon die Adressänderung brachte Key C zu Server A. Gibt der Nutzer Server C selbst ein, gilt er wieder.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_new_address_in_an_outdated_window_does_not_take_a_key_from_outside(bool autoSave)
    {
        using var f = new ControllerFixture(Stt.Saved("custom", ServerA));
        var store = Store(KeyA);
        var vm = await Open(f.Controller, store, autoSave);
        await FromOutside(f, store);

        vm.SttBaseUrl = ServerA2;
        await (autoSave ? vm.Pending : vm.Save());

        Assert.Equal((ServerA2, ""), await Stt.TargetAsync(f.Controller.Settings, store));
        Assert.Equal(Loc.Instance["Key_State_NotHere"], vm.SttKey.StateText);

        vm.SttBaseUrl = ServerC;
        await (autoSave ? vm.Pending : vm.Save());
        Assert.Equal((ServerC, KeyC), await Stt.TargetAsync(f.Controller.Settings, store));
        Assert.True(vm.SttKey.IsSet);
    }

    /// <summary>Ist schon ein Key für eine andere Adresse gemerkt, verdrängt er den nicht, der beim nächsten Wechsel aus der Ablage kommt.</summary>
    [AvaloniaFact]
    public async Task The_key_taken_out_last_is_the_one_that_returns()
    {
        using var f = new ControllerFixture(Stt.Saved("custom", ServerA));
        var store = Store(KeyA);
        var vm = await Open(f.Controller, store, autoSave: true);
        await FromOutside(f, store);
        vm.SttBaseUrl = ServerA2;
        await vm.Pending;
        store.Values[SecretNames.Stt] = KeyB; // „key set stt“ für die neue Adresse

        Stt.Choose(vm, "openai");
        await vm.Pending;
        Stt.Choose(vm, "custom");
        await vm.Pending;

        Assert.Equal((ServerA2, KeyB), await Stt.TargetAsync(f.Controller.Settings, store));
    }

    /// <summary>Rest von Befund 3 der Nachprüfung: „Verbindung testen“ schickte Key C an Server A.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Checking_in_an_outdated_window_sends_no_key_from_outside(bool autoSave)
    {
        using var f = new ControllerFixture(Stt.Saved("custom", ServerA));
        var store = Store(KeyA);
        var checker = new KeyRecordingChecker();
        var vm = await Open(f.Controller, store, autoSave, checker);
        await vm.SttKey.CheckCommand.ExecuteAsync(null);
        Assert.Equal(("custom", ServerA, KeyA), checker.Last);
        await FromOutside(f, store);

        await vm.SttKey.CheckCommand.ExecuteAsync(null);

        Assert.Equal(("custom", ServerA, null), checker.Last);
    }

    /// <summary>Befund 4: Die KI erbt die Adresse der Erkennung; ändert sie sich zwischen Hin- und Rückwechsel, sagt das Feld, was gilt.</summary>
    [AvaloniaFact]
    public async Task A_key_that_waits_for_another_address_is_named_and_returns_with_it()
    {
        var s = Stt.Saved("custom", ServerA);
        s.Llm.ProviderId = "custom";
        using var f = new ControllerFixture(s);
        var store = new MemorySecretStore { Values = { [SecretNames.Llm] = KeyB } };
        var vm = await Open(f.Controller, store, autoSave: true);
        Llm.Choose(vm, "openai");
        vm.SttBaseUrl = ServerA2;
        await vm.Pending;

        Llm.Choose(vm, "custom");
        await vm.Pending;
        Assert.Equal((ServerA2, ""), await Llm.TargetAsync(f.Controller.Settings, store));
        Assert.Equal(Loc.Instance["Key_State_NotHere"], vm.LlmKey.StateText);

        vm.SttBaseUrl = ServerA;
        await vm.Pending;
        Assert.Equal((ServerA, KeyB), await Llm.TargetAsync(f.Controller.Settings, store));
        Assert.True(vm.LlmKey.IsSet);
    }

    /// <summary>
    /// Befund 5: „Der gespeicherte gilt weiter …“ blieb stehen, obwohl das nächste Speichern Key A aus der Ablage nahm. Gelöscht hat
    /// der Nutzer nur Key B: Zurück an Server A gilt Key A wieder, auch nach einem Umweg über einen anderen Anbieter.
    /// </summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task After_dropping_the_new_key_the_stored_one_returns_with_its_address(bool detour)
    {
        var store = Store(KeyA);
        using var w = await new UnsavedWindow(Stt.Saved("custom", ServerA)).OpenAsync(store, ServerB);
        await TypeKey(w.Vm.SttKey, KeyB);
        await w.Vm.SttKey.DeleteCommand.ExecuteAsync(null);
        Assert.Equal(Loc.Instance["Key_NewDropped"], w.Vm.SttKey.Status);

        w.Fail = false;
        if (detour)
        {
            Stt.Choose(w.Vm, "openai");
            await w.Vm.Pending;
            Assert.Equal((OpenAi, ""), await Stt.TargetAsync(w.Controller.Settings, store));
            Stt.Choose(w.Vm, "custom");
            await w.Vm.Pending;
        }
        await ChangeLanguage(w.Vm);
        Assert.Equal((ServerB, ""), await Stt.TargetAsync(w.Controller.Settings, store));
        Assert.Equal(("", Loc.Instance["Key_State_NotHere"]), (w.Vm.SttKey.Status, w.Vm.SttKey.StateText));

        w.Vm.SttBaseUrl = ServerA;
        await w.Vm.Pending;
        Assert.Equal((ServerA, KeyA), await Stt.TargetAsync(w.Controller.Settings, store));
    }

    /// <summary>Befund 6: Vorgemerkt war Key A. Key C kam erst danach und bleibt.</summary>
    [AvaloniaFact]
    public async Task Finish_does_not_delete_a_key_that_came_after_the_delete()
    {
        using var f = new ControllerFixture(Stt.Saved("custom", ServerA));
        var store = Store(KeyA);
        var vm = await Open(f.Controller, store, autoSave: false);
        vm.SttBaseUrl = ServerB;
        await vm.SttKey.DeleteCommand.ExecuteAsync(null);
        vm.SttBaseUrl = ServerA;
        await FromOutside(f, store);

        await vm.Save();

        Assert.Equal((ServerC, KeyC), await Stt.TargetAsync(f.Controller.Settings, store));
    }

    /// <summary>Nachprüfung 1: Das Fenster zeigt schon Server C, dann kommen Server C und Key C von außen. Key C bleibt bei C.</summary>
    [AvaloniaFact]
    public async Task A_key_that_came_for_the_shown_address_stays_there_after_dropping_a_new_one()
    {
        var store = Store(KeyA);
        using var w = await new UnsavedWindow(Stt.Saved("custom", ServerA)).OpenAsync(store, ServerC);
        await TypeKey(w.Vm.SttKey, KeyB);
        await w.Vm.SttKey.DeleteCommand.ExecuteAsync(null);
        w.Fail = false;
        await w.Controller.ApplySettingsAsync(Stt.Saved("custom", ServerC));
        store.Values[SecretNames.Stt] = KeyC;

        await ChangeLanguage(w.Vm);

        Assert.Equal((ServerC, KeyC), await Stt.TargetAsync(w.Controller.Settings, store));
    }

    /// <summary>
    /// Nachprüfung 6: Der neue Key ist verworfen, Key A soll nicht mit an Server B. Scheitert die Ablage, darf Server B nicht schon
    /// gespeichert sein, sonst gehen Diktate mit Key A dorthin.
    /// </summary>
    [AvaloniaTheory]
    [InlineData(true)] // nur der neue Key ist verworfen
    [InlineData(false)] // der gespeicherte Key ist zum Löschen vorgemerkt
    public async Task A_key_that_cannot_leave_the_store_stops_the_new_address(bool typed)
    {
        using var f = new ControllerFixture(Stt.Saved("custom", ServerA));
        var store = new GatedStore();
        var vm = await Open(f.Controller, store, autoSave: false);
        vm.SttBaseUrl = ServerB;
        if (typed)
        {
            await TypeKey(vm.SttKey, KeyB);
        }
        await vm.SttKey.DeleteCommand.ExecuteAsync(null);
        store.FailDelete = true;

        await vm.Save();
        Assert.Equal((ServerA, KeyA), await Stt.TargetAsync(f.Controller.Settings, store));
        Assert.Equal(Loc.Instance["Key_StoreError"], vm.SaveStatus);

        store.FailDelete = false;
        await vm.Save();
        Assert.Equal((ServerB, ""), await Stt.TargetAsync(f.Controller.Settings, store));
        Assert.Empty(store.Values);
    }

    /// <summary>
    /// Wie oben, aber für Server B wartet schon Key B: Fällt die Ablage aus, ist Server B nicht gespeichert, sonst gälte dort Key A.
    /// </summary>
    [AvaloniaTheory]
    [InlineData(true)] // Key A erst gelöscht, dann Key B eingegeben: Die Eingabe ersetzt die Vormerkung
    [InlineData(false)] // Key B ohne „Löschen“ eingegeben
    public async Task The_old_key_does_not_reach_the_new_address_while_a_new_one_waits(bool deletedFirst)
    {
        using var f = new ControllerFixture(Stt.Saved("custom", ServerA));
        var store = new GatedStore();
        var vm = await Open(f.Controller, store, autoSave: false);
        vm.SttBaseUrl = ServerB;
        if (deletedFirst)
        {
            await vm.SttKey.DeleteCommand.ExecuteAsync(null);
        }
        await TypeKey(vm.SttKey, KeyB);
        store.FailDelete = true;

        await vm.Save();
        Assert.Equal((ServerA, KeyA), await Stt.TargetAsync(f.Controller.Settings, store));
        Assert.Equal(Loc.Instance["Key_StoreError"], vm.SaveStatus);

        store.FailDelete = false;
        await vm.Save();
        Assert.Equal((ServerB, KeyB), await Stt.TargetAsync(f.Controller.Settings, store));
    }

    /// <summary>Scheitert das Schreiben der Einstellungen, kommt Key A zurück, und Key B wartet weiter.</summary>
    [AvaloniaFact]
    public async Task A_failed_save_keeps_the_old_key_while_a_new_one_waits()
    {
        var store = Store(KeyA);
        using var w = await new UnsavedWindow(Stt.Saved("custom", ServerA)).OpenAsync(store, ServerB);
        await TypeKey(w.Vm.SttKey, KeyB);

        await w.Vm.Save();
        Assert.Equal((ServerA, KeyA), await Stt.TargetAsync(w.Controller.Settings, store));

        w.Fail = false;
        await w.Vm.Save();
        Assert.Equal((ServerB, KeyB), await Stt.TargetAsync(w.Controller.Settings, store));
    }

    /// <summary>Befund 7: Die Adresse geht zurück, während das Löschen noch auf die Ablage wartet.</summary>
    [AvaloniaFact]
    public async Task Back_at_the_stored_address_while_the_delete_still_runs()
    {
        using var f = new ControllerFixture(Stt.Saved("custom", ServerA));
        var store = new GatedStore();
        var vm = await Open(f.Controller, store, autoSave: false);
        vm.SttBaseUrl = ServerB;
        await TypeKey(vm.SttKey, KeyB);
        store.Gate = new TaskCompletionSource();
        var deleting = vm.SttKey.DeleteCommand.ExecuteAsync(null);

        vm.SttBaseUrl = ServerA;
        store.Gate.SetResult();
        await deleting;

        Assert.Equal(("", Loc.Instance["Key_State_Set"]), (vm.SttKey.Status, vm.SttKey.StateText));
        await vm.Save();
        Assert.Equal((ServerA, KeyA), await Stt.TargetAsync(f.Controller.Settings, store));
    }

    /// <summary>Scheitert die Ablage, steht nie „Key gelöscht.“ da.</summary>
    [AvaloniaFact]
    public async Task A_delete_that_fails_is_not_reported_as_done()
    {
        var store = new GatedStore { FailDelete = true };
        using var w = await new UnsavedWindow(Stt.Saved("custom", ServerA)).OpenAsync(store, ServerB);

        await w.Vm.SttKey.DeleteCommand.ExecuteAsync(null);

        Assert.Equal((Loc.Instance["Key_StoreError"], true), (w.Vm.SttKey.Status, w.Vm.SttKey.IsSet));
        Assert.Equal((ServerA, KeyA), await Stt.TargetAsync(w.Controller.Settings, store));
    }

    /// <summary>Unter Firmen-Verwaltung trifft „Löschen“ den eigenen Key, und „Rückgängig“ lässt ihn an sein festgehaltenes Ziel zurück.</summary>
    [AvaloniaFact]
    public async Task Under_company_management_delete_and_undo_move_only_the_own_key()
    {
        var dir = Directory.CreateTempSubdirectory("wl-keyhome-").FullName;
        try
        {
            var s = Stt.Saved("custom", ServerA);
            var own = new OwnKeyTargets(dir);
            own.Snapshot(s, [SecretNames.Stt]);
            (s.Management.ServerUrl, s.Management.State, s.Management.KeyMode) = ("https://wl.example.com", "approved", "distribute");
            var user = Store(KeyA);
            var company = new MemorySecretStore();
            using var w = new UnsavedWindow(s);
            var store = new CompanySecretStore(user, company, () => w.Controller.Settings, () => PolicySettings.None,
                () => new Dictionary<string, KeyTarget>(), own);
            await w.OpenAsync(store, ServerB);
            Assert.Equal((ServerA, KeyA), await Stt.TargetAsync(w.Controller.Settings, store));

            await w.Vm.SttKey.DeleteCommand.ExecuteAsync(null);
            Assert.Empty(user.Values);

            await w.Vm.SttKey.UndoCommand.ExecuteAsync(null);
            Assert.Equal((ServerA, KeyA), await Stt.TargetAsync(w.Controller.Settings, store));
            Assert.Empty(company.Values);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
