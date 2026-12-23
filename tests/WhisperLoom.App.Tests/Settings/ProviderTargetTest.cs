using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Management;
using WhisperLoom.App.Services;
using WhisperLoom.App.ViewModels;
using WhisperLoom.App.Views;
using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Tests.Settings;

/// <summary>
/// WL-SCHLUESSELZIEL, Prüferrunde 1: Das angezeigte Ziel ist das echte. Geerbte Adressen, Eingabefehler, Firmen-Verwaltung und
/// Störungen der Ablage dürfen weder einen Key an ein anderes Ziel schicken noch einen still verlieren.
/// </summary>
public sealed class ProviderTargetTest
{
    private const string KeyA = "test-key-not-real-231";
    private const string KeyB = "test-key-not-real-232";
    private const string ServerA = "https://a.example.test/v1";
    private const string ServerB = "https://b.example.test/v1";
    private const string OpenAi = "https://api.openai.com/v1";

    private static SettingsViewModel Open(ControllerFixture f, ISecretStore store, IAccessChecker? checker = null, bool autoSave = true)
    {
        Loc.Instance.SetLanguage("de");
        return new SettingsViewModel(f.Controller, store, checker ?? new FakeAccessChecker()) { AutoSave = autoSave };
    }

    private static Task TypeKey(KeyFieldViewModel field, string key)
    {
        field.ReplaceCommand.Execute(null);
        field.NewValue = key;
        return field.SaveKeyCommand.ExecuteAsync(null);
    }

    private static WhisperLoomSettings Stt(string providerId, string url)
    {
        var s = new WhisperLoomSettings();
        (s.Stt.ProviderId, s.Stt.BaseUrl) = (providerId, url);
        s.SttFallback = new() { Enabled = true, ProviderId = "groq" };
        s.Llm.ProviderId = "groq";
        s.LlmFallback = new() { Enabled = true, ProviderId = "groq" };
        return s;
    }

    /// <summary>Befund 1: Erkennung auf Server A mit Key, Text auf Server B ohne Key.</summary>
    [AvaloniaFact]
    public async Task A_second_own_server_does_not_get_the_key_of_the_first()
    {
        using var f = new ControllerFixture(Stt("custom", ServerA));
        var store = new MemorySecretStore { Values = { [SecretNames.Stt] = KeyA } };
        var vm = Open(f, store);
        var llm = new AccessSlot(SecretNames.Llm);

        llm.Choose(vm, "custom");
        llm.TypeAddress(vm, ServerB);
        await vm.Pending;

        Assert.Equal((ServerB, ""), await llm.TargetAsync(f.Controller.Settings, store));
    }

    /// <summary>Befund 2: Ohne eigene Adresse gilt die der Erkennung. Die Seite sagt es, und „Verbindung testen“ prüft genau dieses Ziel.</summary>
    [AvaloniaTheory]
    [InlineData(SecretNames.SttFallback)]
    [InlineData(SecretNames.Llm)]
    [InlineData(SecretNames.LlmFallback)]
    public async Task An_inherited_address_is_named_and_checked(string name)
    {
        using var f = new ControllerFixture(Stt("openai", ServerA));
        var store = new MemorySecretStore();
        var checker = new KeyRecordingChecker();
        var vm = Open(f, store, checker);
        var slot = new AccessSlot(name);
        string Hint() => name switch
        {
            SecretNames.SttFallback => vm.SttFallbackAddressHint,
            SecretNames.Llm => vm.LlmAddressHint,
            _ => vm.LlmFallbackAddressHint,
        };
        Assert.Equal("", Hint());

        slot.Choose(vm, "openai");
        await vm.Pending;
        await TypeKey(slot.Field(vm), KeyB);
        await slot.Field(vm).CheckCommand.ExecuteAsync(null);

        Assert.Equal((ServerA, KeyB), await slot.TargetAsync(f.Controller.Settings, store));
        Assert.Equal(("openai", ServerA, KeyB), checker.Last);
        Assert.Contains(ServerA, Hint(), StringComparison.Ordinal);

        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        slot.TypeAddress(vm, OpenAi); // eigene Adresse: nichts mehr geerbt
        await vm.Pending;
        Assert.Equal("", Hint());
        Assert.Contains(raised, n => n!.EndsWith("AddressHint", StringComparison.Ordinal));
        Assert.Equal((OpenAi, KeyB), await slot.TargetAsync(f.Controller.Settings, store));
    }

    /// <summary>Befund 6 und 7: Zur ungültigen Adresse passt kein Key; der Wechsel räumt den Text mit seinem Fehler weg.</summary>
    [AvaloniaFact]
    public async Task With_an_invalid_address_no_key_is_stored_or_sent_and_a_switch_clears_the_text()
    {
        Loc.Instance.SetLanguage("de");
        using var f = new ControllerFixture(Stt("custom", ServerA));
        var store = new MemorySecretStore { Values = { [SecretNames.Stt] = KeyA } };
        var checker = new KeyRecordingChecker();
        var window = new SettingsWindow(new SettingsViewModel(f.Controller, store, checker));
        window.Show();
        var vm = window.Settings!;
        await vm.LoadKeysAsync();
        SettingsUi.Show(window, "recognition");
        var box = SettingsUi.Row(window, "stt.baseUrl").GetVisualDescendants().OfType<TextBox>().First();
        box.Focus();
        box.Text = "b.example.test/v1";
        SettingsUi.Named<ComboBox>(window, "SttProviderBox").Focus();
        Dispatcher.UIThread.RunJobs();
        Assert.NotEqual("", vm.Errors["stt.baseUrl"]);

        await TypeKey(vm.SttKey, KeyB);
        Assert.Equal(KeyA, store.Values[SecretNames.Stt]);
        Assert.Equal(Loc.Instance["Key_AddressFirst"], vm.SttKey.Status);
        Assert.Equal(KeyB, vm.SttKey.NewValue); // Eingabe bleibt stehen
        await vm.SttKey.CheckCommand.ExecuteAsync(null);
        Assert.Null(checker.Last);

        vm.SttProvider = vm.SttProviders.Single(c => c.Value == "groq");
        await vm.Pending;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("", vm.Errors["stt.baseUrl"]);
        Assert.Equal("", box.Text ?? "");
        vm.SttProvider = vm.SttProviders.Single(c => c.Value == "openai");
        box.Focus();
        box.Text = "ki-proxy.example.test";
        SettingsUi.Named<ComboBox>(window, "SttProviderBox").Focus();
        Dispatcher.UIThread.RunJobs();
        Assert.NotEqual("", vm.Errors["stt.baseUrl"]);
        vm.SttProvider = vm.SttProviders.Single(c => c.Value == "groq"); // Adresse vorher und nachher leer
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("", box.Text ?? "");
        window.Close();
    }

    /// <summary>Befund 3: Eine kurz gesperrte Datei wirft <see cref="UnauthorizedAccessException"/>; danach speichert das Fenster weiter.</summary>
    [AvaloniaFact]
    public async Task A_locked_store_is_reported_and_later_changes_are_saved()
    {
        using var f = new ControllerFixture(Stt("custom", ServerA));
        var store = new LockedOnceStore();
        store.Values[SecretNames.Stt] = KeyA;
        var vm = Open(f, store);
        store.Locked = true;

        vm.SttProvider = vm.SttProviders.Single(c => c.Value == "openai");
        await vm.Pending;
        Assert.Equal(Loc.Instance["Key_StoreError"], vm.SaveStatus);
        Assert.Equal("custom", f.Controller.Settings.Stt.ProviderId);
        await TypeKey(vm.LlmKey, KeyB);
        Assert.Equal(Loc.Instance["Key_StoreError"], vm.LlmKey.Status);

        store.Locked = false;
        vm.Language = vm.Languages.Single(c => c.Value == "en");
        await vm.Pending;
        Assert.Equal(("en", "openai"), (f.Controller.Settings.Language, f.Controller.Settings.Stt.ProviderId));
        Assert.Empty(store.Values);
    }

    private sealed class LockedOnceStore : ISecretStore
    {
        public Dictionary<string, string> Values { get; } = [];
        public bool Locked { get; set; }
        public string Kind => "Test";

        private void Guard()
        {
            if (Locked) throw new UnauthorizedAccessException("Test: Datei gesperrt");
        }

        public Task<string?> GetAsync(string name, CancellationToken ct) => Task.FromResult(Values.GetValueOrDefault(name));

        public Task SetAsync(string name, string value, CancellationToken ct)
        {
            Guard();
            Values[name] = value;
            return Task.CompletedTask;
        }

        public Task DeleteAsync(string name, CancellationToken ct)
        {
            Guard();
            Values.Remove(name);
            return Task.CompletedTask;
        }
    }

    /// <summary>
    /// Befund 5: Die Firma gibt ihren Proxy vor, der eigene OpenAI-Key liegt mit festgehaltenem Ziel daneben. Zurück zu OpenAI gilt
    /// er wieder; zu Groq geht er nicht.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("openai", OpenAi, KeyA)]
    [InlineData("groq", "https://api.groq.com/openai/v1", "")]
    public async Task An_own_key_kept_beside_the_company_proxy_only_returns_to_its_provider(string providerId, string url, string key)
    {
        var dir = Directory.CreateTempSubdirectory("wl-target-").FullName;
        try
        {
            var own = new OwnKeyTargets(dir);
            var slot = new AccessSlot(SecretNames.Stt);
            var before = Stt("openai", "");
            own.Snapshot(before, [SecretNames.Stt]);
            var s = Stt(CompanyProvider.EntryId, "");
            s.Management.ServerUrl = "https://wl.example.com";
            s.Management.State = "approved";
            s.Management.KeyMode = "proxy";
            using var f = new ControllerFixture(s);
            var user = new MemorySecretStore { Values = { [SecretNames.Stt] = KeyA } };
            var store = new CompanySecretStore(user, new MemorySecretStore(), () => f.Controller.Settings, () => PolicySettings.None,
                () => new Dictionary<string, KeyTarget>(), own);
            var vm = Open(f, store);
            await vm.LoadKeysAsync();

            slot.Choose(vm, providerId);
            await vm.Pending;

            Assert.Equal((url, key), await slot.TargetAsync(f.Controller.Settings, store));
            Assert.Equal(key.Length > 0, vm.SttKey.IsSet);
            Assert.Equal(key.Length > 0 ? "" : Loc.Instance["Key_OlderProvider"], vm.SttKey.Status);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>Befund 9: „Löschen“ trifft den angezeigten, noch nicht gespeicherten Key, nicht den des gespeicherten Servers.</summary>
    [AvaloniaFact]
    public async Task Deleting_a_waiting_key_leaves_the_stored_one()
    {
        using var f = new ControllerFixture(Stt("custom", ServerA));
        var store = new MemorySecretStore { Values = { [SecretNames.Stt] = KeyA } };
        var vm = Open(f, store, autoSave: false);
        vm.SttBaseUrl = ServerB;
        await TypeKey(vm.SttKey, KeyB);

        await vm.SttKey.DeleteCommand.ExecuteAsync(null);
        Assert.Equal(KeyA, store.Values[SecretNames.Stt]);
        await vm.SttKey.UndoCommand.ExecuteAsync(null);
        Assert.Equal(KeyA, store.Values[SecretNames.Stt]);

        await vm.Save();
        Assert.Equal((ServerB, KeyB), (f.Controller.Settings.Stt.BaseUrl, store.Values[SecretNames.Stt]));
    }

    /// <summary>Befund 12: Eine neue Arbeitskopie übernimmt einen wartenden Key nur, wenn sie dasselbe Ziel zeigt.</summary>
    [AvaloniaTheory]
    [InlineData(ServerB, true)]
    [InlineData("https://c.example.test/v1", false)]
    public async Task A_new_working_copy_takes_a_waiting_key_only_for_the_same_target(string nowSaved, bool taken)
    {
        using var f = new ControllerFixture(Stt("custom", ServerA));
        var store = new MemorySecretStore();
        var vm = Open(f, store, autoSave: false);
        vm.SttBaseUrl = ServerB;
        await TypeKey(vm.SttKey, KeyB);
        await f.Controller.ApplySettingsAsync(Stt("custom", nowSaved));

        var fresh = vm.Reopen();
        await fresh.LoadKeysAsync();

        Assert.Equal(taken, fresh.SttKey.IsSet);
        await fresh.Save();
        Assert.Equal(taken ? KeyB : null, store.Values.GetValueOrDefault(SecretNames.Stt));
    }

    [AvaloniaFact]
    public async Task A_waiting_key_is_not_stored_for_another_address()
    {
        var store = new MemorySecretStore();
        var shown = ("custom", ServerB);
        var saved = new KeyTarget("custom", ServerA);
        var slot = new AccessKeySlot(SecretNames.Stt, store, () => shown, () => saved);
        Assert.False(await slot.SetAsync(KeyB, shown));

        await slot.StoreHeldAsync();
        Assert.Empty(store.Values);

        saved = new KeyTarget("custom", ServerB);
        await slot.StoreHeldAsync();
        Assert.Equal(KeyB, store.Values[SecretNames.Stt]);
    }

    /// <summary>„Vom Server laden“ vor dem Speichern: Die Ablage hat noch den Key des alten Anbieters.</summary>
    [AvaloniaFact]
    public async Task Loading_models_before_the_save_sends_no_stored_key()
    {
        await using var server = new WhisperLoom.Core.Tests.Support.FakeServer();
        var seen = new List<string>();
        server.Map("/v1/models", r =>
        {
            seen.Add(r.Header("Authorization") ?? "");
            return new WhisperLoom.Core.Tests.Support.FakeResponse(200, """{"data":[{"id":"m1"}]}""");
        });
        using var f = new ControllerFixture(Stt("openai", ""));
        var store = new MemorySecretStore { Values = { [SecretNames.Stt] = KeyA } };
        var vm = Open(f, store, autoSave: false);
        vm.SttProvider = vm.SttProviders.Single(c => c.Value == "custom");
        vm.SttBaseUrl = server.Url("/v1");

        Assert.Null(await vm.LoadServerModelsAsync("stt", ModelKind.Stt));
        await TypeKey(vm.SttKey, KeyB);
        Assert.Null(await vm.LoadServerModelsAsync("stt", ModelKind.Stt));

        Assert.All(seen, r => Assert.DoesNotContain(KeyA, r, StringComparison.Ordinal));
        Assert.Contains(KeyB, seen[^1], StringComparison.Ordinal);
    }

    /// <summary>Ein Prüfergebnis gilt nur für den Anbieter, der geprüft wurde.</summary>
    [AvaloniaFact]
    public async Task A_late_check_result_is_not_shown_for_the_next_provider()
    {
        using var f = new ControllerFixture(Stt("openai", ""));
        var store = new MemorySecretStore { Values = { [SecretNames.Stt] = KeyA } };
        var checker = new HeldChecker();
        var vm = Open(f, store, checker);
        await vm.LoadKeysAsync();

        var checking = vm.SttKey.CheckCommand.ExecuteAsync(null);
        vm.SttProvider = vm.SttProviders.Single(c => c.Value == "groq");
        await vm.Pending;
        checker.Result.SetResult(new AccessResult(true, "Access_Ok", 200));
        await checking;

        Assert.Equal(Loc.Instance.Format("Key_OtherProvider", "OpenAI"), vm.SttKey.Status);
    }

    private sealed class HeldChecker : IAccessChecker
    {
        public TaskCompletionSource<AccessResult> Result { get; } = new();

        public Task<AccessResult> CheckAsync(string providerId, string baseUrl, string? key, CancellationToken ct) => Result.Task;
    }

    [AvaloniaFact]
    public async Task An_address_locked_by_it_stays_when_the_provider_changes()
    {
        using var f = new ControllerFixture(Stt("openai", ServerA));
        f.Controller.Policy = new PolicySettings { Locked = ["stt.baseUrl"] };
        var vm = Open(f, new MemorySecretStore());

        vm.SttProvider = vm.SttProviders.Single(c => c.Value == "groq");
        await vm.Pending;

        Assert.Equal(ServerA, vm.SttBaseUrl); // die Anzeige bleibt beim echten Ziel
        Assert.Equal(("groq", ServerA), (f.Controller.Settings.Stt.ProviderId, f.Controller.Settings.Stt.BaseUrl));
    }
}
