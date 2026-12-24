using System.Text.Json;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Management;
using WhisperLoom.App.Services;
using WhisperLoom.App.ViewModels;
using WhisperLoom.App.Views;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Tests.Settings;

/// <summary>
/// „Auf Firmenvorgabe zurücksetzen“ löscht einen Key, der danach an ein neues Ziel ginge, erst mit dem gelungenen Speichern. Scheitert
/// es oder lehnt die Richtlinie ab, ist der Key wieder da, und die Meldung sagt es.
/// </summary>
public sealed class ResetKeepsKeyTest
{
    private const string ServerKey = "test-key-not-real-281";
    private const string OtherKey = "test-key-not-real-282";
    private const string CompanyKey = "test-key-not-real-283";
    private const string Server = "https://stt.example.test/v1";
    private const string Proxy = "https://ki-proxy.example.test/v1";

    /// <summary>Ablage, in deren Löschen etwas dazwischenkommen und deren Schreiben scheitern kann (Secret Service).</summary>
    private sealed class HookedStore : ISecretStore
    {
        public Dictionary<string, string> Values { get; } = [];
        public Func<string, Task>? OnDelete { get; set; }
        public bool FailSet { get; set; }
        public bool FailGet { get; set; }
        public List<string> Deleted { get; } = [];
        public string Kind => "Test";

        public Task<string?> GetAsync(string name, CancellationToken ct) =>
            FailGet ? throw new IOException("Test: Ablage weg") : Task.FromResult(Values.GetValueOrDefault(name));

        public Task SetAsync(string name, string value, CancellationToken ct)
        {
            Values[name] = FailSet ? throw new IOException("Test: Ablage weg") : value;
            return Task.CompletedTask;
        }

        public async Task DeleteAsync(string name, CancellationToken ct)
        {
            await (OnDelete?.Invoke(name) ?? Task.CompletedTask);
            Values.Remove(name);
            Deleted.Add(name);
        }
    }

    /// <summary>Einstellungsfenster mit eigener Ablage; das Schreiben der Einstellungsdatei kann scheitern.</summary>
    private sealed class Rig : IDisposable
    {
        private readonly ControllerFixture _f = new();

        public Rig(WhisperLoomSettings settings, PolicySettings policy, string language = "de", Func<Rig, ISecretStore>? store = null)
        {
            Loc.Instance.SetLanguage(language);
            var desktop = SettingsStore.Desktop(settings);
            desktop.UiLanguage = language;
            SettingsStore.SetDesktop(settings, desktop);
            Controller = new DictationController(_f.Recorder, _f.Pipeline, _f.Sink, _f.History, _f.Log, settings,
                _ => { if (SaveError is not null) throw SaveError; }, () => _f.Now)
            { Policy = policy };
            Window = new SettingsWindow(new SettingsViewModel(Controller, store?.Invoke(this) ?? Store, new FakeAccessChecker()));
            Window.Show();
        }

        public Exception? SaveError { get; set; }
        public DictationController Controller { get; }
        public HookedStore Store { get; } = new();
        public SettingsWindow Window { get; }
        public string Notice => Window.Shell!.SaveNotice;

        /// <summary>Wie der Knopf an der Zeile, samt neuer Arbeitskopie danach.</summary>
        public Task ResetAsync(string path) => Window.Shell!.ResetToDefaultAsync(path);

        public void Dispose()
        {
            Window.Close();
            _f.Dispose();
        }
    }

    private static Dictionary<string, JsonElement> Defaults(params (string Path, object Value)[] values) =>
        values.ToDictionary(v => v.Path, v => JsonSerializer.SerializeToElement(v.Value));

    private static PolicySettings OpenAiDefault => new() { Defaults = Defaults(("stt.providerId", "openai")) };

    private static WhisperLoomSettings OwnServer()
    {
        var s = new WhisperLoomSettings();
        (s.Stt.ProviderId, s.Stt.BaseUrl) = (Core.Api.ProviderCatalog.CustomId, Server);
        return s;
    }

    private static string Lines(params string[] keys) => string.Join(Environment.NewLine, keys.Select(k => Loc.Instance[k]));

    [AvaloniaTheory]
    [InlineData("de")]
    [InlineData("en")]
    public async Task A_failed_save_brings_the_key_back_and_the_message_says_so(string language)
    {
        using var r = new Rig(OwnServer(), OpenAiDefault, language);
        r.Store.Values[SecretNames.Stt] = ServerKey;
        r.SaveError = new IOException("disk full");

        await r.ResetAsync("stt.providerId");

        Assert.Equal([SecretNames.Stt], r.Store.Deleted); // war vor dem Schreiben draußen: Er erreicht das neue Ziel nie
        Assert.Equal(ServerKey, r.Store.Values[SecretNames.Stt]);
        Assert.Equal((Core.Api.ProviderCatalog.CustomId, Server), (r.Controller.Settings.Stt.ProviderId, r.Controller.Settings.Stt.BaseUrl));
        Assert.Equal((Lines("Settings_ResetFailed", "Key_ResetKept"), true), (r.Notice, r.Window.Shell!.SaveFailed));
    }

    [AvaloniaFact]
    public async Task An_unexpected_error_brings_the_key_back_too()
    {
        using var r = new Rig(OwnServer(), OpenAiDefault);
        r.Store.Values[SecretNames.Stt] = ServerKey;
        r.SaveError = new InvalidOperationException("Test: unerwartet");

        await Assert.ThrowsAsync<InvalidOperationException>(() => r.ResetAsync("stt.providerId"));

        Assert.Equal(ServerKey, r.Store.Values[SecretNames.Stt]);
    }

    /// <summary>Die Vorgabe steht nicht in der Freigabeliste: Das Zurücksetzen wird abgelehnt, bevor ein Key die Ablage verlässt.</summary>
    [AvaloniaFact]
    public async Task A_default_the_policy_refuses_deletes_no_key()
    {
        var policy = new PolicySettings { AllowedProviders = [Core.Api.ProviderCatalog.CustomId], Defaults = Defaults(("stt.providerId", "openai")) };
        using var r = new Rig(OwnServer(), policy);
        r.Store.Values[SecretNames.Stt] = ServerKey;

        await r.ResetAsync("stt.providerId");

        Assert.Empty(r.Store.Deleted);
        Assert.Equal(ServerKey, r.Store.Values[SecretNames.Stt]);
        Assert.Equal(Server, r.Controller.Settings.Stt.BaseUrl);
        Assert.Contains("stt.providerId", r.Notice, StringComparison.Ordinal);
        Assert.EndsWith(Loc.Instance["Key_ResetKept"], r.Notice, StringComparison.Ordinal);
    }

    /// <summary>
    /// Der Key der Erkennung ist gesperrt, ihre Adresse auch. Die Textverbesserung erbte danach diese Adresse, ihr Key ginge also an
    /// ein neues Ziel. Das Zurücksetzen scheitert am gesperrten Key, und beide Keys bleiben.
    /// </summary>
    [AvaloniaFact]
    public async Task A_locked_key_refuses_the_reset_and_the_key_of_another_access_stays()
    {
        var policy = new PolicySettings { Locked = ["stt.baseUrl", "secrets.stt"], Defaults = Defaults(("stt.providerId", "openai")) };
        var settings = OwnServer();
        (settings.Stt.BaseUrl, settings.Llm.ProviderId) = (Proxy, "openai");
        using var r = new Rig(settings, policy);
        r.Store.Values[SecretNames.Stt] = CompanyKey;
        r.Store.Values[SecretNames.Llm] = OtherKey;

        await r.ResetAsync("stt.providerId");

        Assert.Equal((CompanyKey, OtherKey), (r.Store.Values[SecretNames.Stt], r.Store.Values[SecretNames.Llm]));
        Assert.Equal(Core.Api.ProviderCatalog.CustomId, r.Controller.Settings.Stt.ProviderId);
        Assert.Equal(Lines("Key_LockedTarget", "Key_ResetKept"), r.Notice);
    }

    /// <summary>Der Key eines eigenen Anbieters gehört zu keinem der vier Zugänge; die Vorgabe gibt demselben Eintrag eine andere Adresse.</summary>
    [AvaloniaFact]
    public async Task The_key_of_an_own_provider_comes_back_after_a_failed_save()
    {
        const string name = ProvidersSettings.CustomPrefix + "acme";
        var entry = new { id = "acme", name = "Acme", protocol = "openai", baseUrl = "https://firma.example.test/v1" };
        var settings = new WhisperLoomSettings();
        settings.Providers.Custom.Add(new CustomProvider { Id = "acme", Name = "Acme", Protocol = "openai", BaseUrl = "https://acme.example.test/v1" });
        using var r = new Rig(settings, new PolicySettings { Defaults = Defaults(("providers.custom", new[] { entry })) });
        r.Store.Values[name] = OtherKey;
        r.SaveError = new IOException("disk full");

        await r.ResetAsync("providers.custom");

        Assert.Equal([name], r.Store.Deleted);
        Assert.Equal(OtherKey, r.Store.Values[name]);
        Assert.Equal(Lines("Settings_ResetFailed", "Key_ResetKept"), r.Notice);

        r.SaveError = null;
        await r.ResetAsync("providers.custom");
        Assert.False(r.Store.Values.ContainsKey(name));
        Assert.Equal(Lines("Key_ResetRemoved"), r.Notice);
    }

    [AvaloniaFact]
    public async Task If_a_later_key_cannot_be_removed_the_earlier_one_comes_back()
    {
        var policy = new PolicySettings { Defaults = Defaults(("stt.baseUrl", "https://firma.example.test/v1")) };
        using var r = new Rig(OwnServer(), policy); // Textverbesserung „wie Erkennung“: Ihr Key ginge ebenfalls an die Firma
        r.Store.Values[SecretNames.Stt] = ServerKey;
        r.Store.Values[SecretNames.Llm] = OtherKey;
        r.Store.OnDelete = _ => r.Store.Deleted.Count == 1 ? throw new IOException("Test: Ablage weg") : Task.CompletedTask;

        await r.ResetAsync("stt.baseUrl");

        Assert.Equal((ServerKey, OtherKey), (r.Store.Values[SecretNames.Stt], r.Store.Values[SecretNames.Llm]));
        Assert.Equal(Server, r.Controller.Settings.Stt.BaseUrl);
        Assert.Equal(Lines("Key_StoreError", "Key_ResetKept"), r.Notice);
    }

    [AvaloniaFact]
    public async Task If_the_key_cannot_be_put_back_the_message_says_it_is_gone()
    {
        using var r = new Rig(OwnServer(), OpenAiDefault);
        r.Store.Values[SecretNames.Stt] = ServerKey;
        r.SaveError = new IOException("disk full");
        r.Store.FailSet = true;

        await r.ResetAsync("stt.providerId");

        Assert.Empty(r.Store.Values);
        Assert.Equal(Lines("Settings_ResetFailed", "Key_ResetLost"), r.Notice);
    }

    /// <summary>Die Ablage fällt nach dem ersten Löschen ganz aus: Auch dann sagt die Meldung, dass der Key fehlt.</summary>
    [AvaloniaFact]
    public async Task If_the_store_stays_away_after_a_removal_the_message_says_the_key_is_gone()
    {
        var policy = new PolicySettings { Defaults = Defaults(("stt.baseUrl", "https://firma.example.test/v1")) };
        using var r = new Rig(OwnServer(), policy);
        r.Store.Values[SecretNames.Stt] = ServerKey;
        r.Store.Values[SecretNames.Llm] = OtherKey;
        var calls = 0;
        r.Store.OnDelete = _ =>
        {
            if (++calls == 1)
            {
                return Task.CompletedTask;
            }
            r.Store.FailGet = r.Store.FailSet = true;
            throw new IOException("Test: Ablage weg");
        };

        await r.ResetAsync("stt.baseUrl");

        Assert.Equal(Server, r.Controller.Settings.Stt.BaseUrl);
        Assert.Single(r.Store.Values); // einer von beiden ist verloren
        Assert.Equal(Lines("Key_StoreError", "Key_ResetLost"), r.Notice);
    }

    /// <summary>Schon das erste Löschen scheitert: Es ist nichts verloren, also steht auch nichts davon da.</summary>
    [AvaloniaFact]
    public async Task If_the_store_is_away_before_anything_was_removed_no_loss_is_reported()
    {
        using var r = new Rig(OwnServer(), OpenAiDefault);
        r.Store.Values[SecretNames.Stt] = ServerKey;
        r.Store.OnDelete = _ =>
        {
            r.Store.FailGet = r.Store.FailSet = true;
            throw new IOException("Test: Ablage weg");
        };

        await r.ResetAsync("stt.providerId");

        Assert.Equal(ServerKey, r.Store.Values[SecretNames.Stt]);
        Assert.Equal(Lines("Key_StoreError"), r.Notice);
    }

    /// <summary>Kommt während des Zurücksetzens ein <c>reload</c>, ist das Fenster noch immer das Fenster: Das Modell bleibt.</summary>
    [AvaloniaFact]
    public async Task A_reload_during_the_reset_does_not_clear_the_model_in_the_settings_window()
    {
        var settings = OwnServer();
        settings.Stt.Model = "Systran/faster-whisper-small";
        using var r = new Rig(settings, OpenAiDefault);
        r.Store.Values[SecretNames.Stt] = ServerKey;
        r.Store.OnDelete = async _ =>
        {
            r.Store.OnDelete = null;
            var next = OwnServer();
            (next.Stt.Model, next.History.Size) = ("Systran/faster-whisper-small", 250);
            await r.Controller.ReloadSettingsAsync(next);
            Dispatcher.UIThread.RunJobs(); // das Fenster baut sich jetzt neu auf
        };

        await r.ResetAsync("stt.providerId");

        var stt = r.Controller.Settings.Stt;
        Assert.Equal(("openai", "", "Systran/faster-whisper-small", 250), (stt.ProviderId, stt.BaseUrl, stt.Model, r.Controller.Settings.History.Size));
    }

    [AvaloniaFact]
    public async Task A_key_deleted_by_a_successful_reset_does_not_come_back_with_a_later_failed_save()
    {
        using var r = new Rig(OwnServer(), OpenAiDefault);
        r.Store.Values[SecretNames.Stt] = ServerKey;
        var vm = r.Window.Settings!;

        await vm.ResetToDefaultAsync("stt.providerId", r.Window.Shell!.Managed.Source); // ohne neue Arbeitskopie
        Assert.Equal(("openai", ""), (r.Controller.Settings.Stt.ProviderId, r.Controller.Settings.Stt.BaseUrl));
        Assert.Equal(Lines("Key_ResetRemoved"), r.Notice);
        r.SaveError = new IOException("disk full");
        await vm.ResetToDefaultAsync("stt.providerId", r.Window.Shell!.Managed.Source);

        Assert.Empty(r.Store.Values);
        Assert.Equal(Lines("Settings_ResetFailed"), r.Notice); // es gab keinen Key mehr, also auch kein Wort dazu
    }

    /// <summary>Während der Key draußen ist, stellt die IT auf einen anderen Server um: Der alte Key darf nicht dorthin zurück.</summary>
    [AvaloniaFact]
    public async Task A_key_does_not_come_back_to_a_server_that_arrived_meanwhile()
    {
        using var r = new Rig(OwnServer(), OpenAiDefault);
        r.Store.Values[SecretNames.Stt] = ServerKey;
        r.Store.OnDelete = async _ =>
        {
            r.Store.OnDelete = null;
            var next = OwnServer();
            next.Stt.BaseUrl = "https://neu.example.test/v1";
            await r.Controller.ApplySettingsAsync(next);
            r.SaveError = new IOException("disk full");
        };

        await r.ResetAsync("stt.providerId");

        Assert.Equal("https://neu.example.test/v1", r.Controller.Settings.Stt.BaseUrl);
        Assert.Empty(r.Store.Values);
        Assert.Equal(Lines("Settings_ResetFailed", "Key_ResetLost"), r.Notice);
        // Den alten Key neu einzugeben wäre hier falsch, er ginge an den neuen Server: Die Meldung schickt erst zur Adresse.
        Assert.Contains("Prüfe Anbieter und Adresse", Loc.LoadTable("de")["Key_ResetLost"], StringComparison.Ordinal);
        Assert.Contains("Check the provider and address", Loc.LoadTable("en")["Key_ResetLost"], StringComparison.Ordinal);
    }

    /// <summary>Unter Firmen-Verwaltung liest die Ablage evtl. den Key der Firma: Zurück kommt nur der eigene.</summary>
    [AvaloniaFact]
    public async Task On_a_managed_device_the_own_key_comes_back_and_not_the_one_of_the_company()
    {
        var dir = Directory.CreateTempSubdirectory("wl-reset-").FullName;
        try
        {
            var settings = OwnServer();
            (settings.Management.ServerUrl, settings.Management.State, settings.Management.KeyMode) = ("https://wl.example.com", "approved", "distribute");
            var policy = OpenAiDefault;
            var company = new MemorySecretStore();
            company.Values[SecretNames.Stt] = CompanyKey;
            var target = new Dictionary<string, KeyTarget> { [SecretNames.Stt] = new(Core.Api.ProviderCatalog.CustomId, Server) };
            using var r = new Rig(settings, policy, store: rig =>
                new CompanySecretStore(rig.Store, company, () => rig.Controller.Settings, () => policy, () => target, new OwnKeyTargets(dir)));
            r.Store.Values[SecretNames.Stt] = ServerKey;
            r.SaveError = new IOException("disk full");

            await r.ResetAsync("stt.providerId");

            Assert.Equal([SecretNames.Stt], r.Store.Deleted);
            Assert.Equal(ServerKey, r.Store.Values[SecretNames.Stt]);
            Assert.Equal(CompanyKey, company.Values[SecretNames.Stt]);
            Assert.Equal(Lines("Settings_ResetFailed", "Key_ResetKept"), r.Notice);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
