using Avalonia.Headless.XUnit;
using WhisperLoom.App.Design;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;
using WhisperLoom.App.ViewModels;
using WhisperLoom.App.ViewModels.Settings;
using WhisperLoom.App.Views;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Pipeline;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Tests.Settings;

/// <summary>
/// WL-SCHLUESSELZIEL, Einstellungsfenster (Sofort-Speichern): Adresse und Key eines Zugangs gehören zu dem Anbieter, für den sie
/// eingegeben wurden. Nach einem Wechsel gehen Diktate und Key nur an den gewählten Anbieter, für alle vier Zugänge.
/// </summary>
public sealed class ProviderSwitchTest
{
    private const string ServerKey = "test-key-not-real-201";
    private const string CloudKey = "test-key-not-real-202";
    private const string Server = "https://stt.example.test/v1";
    private const string OpenAi = "https://api.openai.com/v1";

    private sealed class Window : IDisposable
    {
        public Window(WhisperLoomSettings settings, ISecretStore? secrets = null, PolicySettings? policy = null)
        {
            Loc.Instance.SetLanguage("de");
            F = new ControllerFixture(settings);
            F.Controller.Policy = policy ?? PolicySettings.None;
            Secrets = secrets ?? Memory;
            View = new SettingsWindow(new SettingsViewModel(F.Controller, Secrets, Checker));
            View.Show();
        }

        public ControllerFixture F { get; }
        public MemorySecretStore Memory { get; } = new();
        public ISecretStore Secrets { get; }
        public KeyRecordingChecker Checker { get; } = new();
        public SettingsWindow View { get; }
        public SettingsViewModel Vm => View.Settings!;
        public WhisperLoomSettings Saved => F.Controller.Settings;

        public void Dispose()
        {
            View.Close();
            F.Dispose();
        }
    }

    public static TheoryData<string> Slots => [.. SecretNames.All];

    private static async Task TypeKey(KeyFieldViewModel field, string key)
    {
        field.ReplaceCommand.Execute(null);
        field.NewValue = key;
        await field.SaveKeyCommand.ExecuteAsync(null);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Slots))]
    public async Task Switching_from_the_own_server_sends_dictations_and_key_only_to_the_new_provider(string name)
    {
        var slot = new AccessSlot(name);
        using var w = new Window(slot.Saved("custom", Server));
        w.Memory.Values[name] = ServerKey;
        await w.Vm.LoadKeysAsync();

        slot.Choose(w.Vm, "openai");
        await w.Vm.Pending;

        Assert.Equal((OpenAi, ""), await slot.TargetAsync(w.Saved, w.Secrets)); // weder alte Adresse noch alter Key
        Assert.Equal("", slot.Address(w.Vm));
        Assert.False(slot.Field(w.Vm).IsSet);

        await TypeKey(slot.Field(w.Vm), CloudKey);
        Assert.Equal((OpenAi, CloudKey), await slot.TargetAsync(w.Saved, w.Secrets));
    }

    [AvaloniaTheory]
    [MemberData(nameof(Slots))]
    public async Task Switching_to_the_own_server_never_sends_it_the_key_of_the_old_provider(string name)
    {
        var slot = new AccessSlot(name);
        using var w = new Window(slot.Saved("openai", ""));
        w.Memory.Values[name] = CloudKey;
        await w.Vm.LoadKeysAsync();

        // Die Adresse kommt erst nach dem Wechsel: Zwischenstand ohne Ziel darf den Key nicht mitnehmen.
        slot.Choose(w.Vm, "custom");
        await w.Vm.Pending;
        slot.TypeAddress(w.Vm, Server);
        await w.Vm.Pending;
        await slot.Field(w.Vm).CheckCommand.ExecuteAsync(null);

        Assert.Equal((Server, ""), await slot.TargetAsync(w.Saved, w.Secrets));
        Assert.Equal(("custom", Server, null), w.Checker.Last);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Slots))]
    public async Task Switching_back_restores_address_and_key_together_while_the_window_is_open(string name)
    {
        var slot = new AccessSlot(name);
        using var w = new Window(slot.Saved("custom", Server));
        w.Memory.Values[name] = ServerKey;
        await w.Vm.LoadKeysAsync();

        slot.Choose(w.Vm, "openai");
        await w.Vm.Pending;
        await TypeKey(slot.Field(w.Vm), CloudKey);
        slot.Choose(w.Vm, "custom");
        await w.Vm.Pending;

        Assert.Equal((Server, ServerKey), await slot.TargetAsync(w.Saved, w.Secrets));
        Assert.True(slot.Field(w.Vm).IsSet);

        slot.Choose(w.Vm, "openai");
        await w.Vm.Pending;
        Assert.Equal((OpenAi, CloudKey), await slot.TargetAsync(w.Saved, w.Secrets));
    }

    [AvaloniaTheory]
    [MemberData(nameof(Slots))]
    public async Task After_closing_the_window_switching_back_starts_empty(string name)
    {
        var slot = new AccessSlot(name);
        using var w = new Window(slot.Saved("custom", Server));
        w.Memory.Values[name] = ServerKey;
        slot.Choose(w.Vm, "openai");
        await w.Vm.Pending;

        var later = new SettingsViewModel(w.F.Controller, w.Secrets, w.Checker) { AutoSave = true };
        await later.LoadKeysAsync();
        slot.Choose(later, "custom");
        await later.Pending;

        Assert.Equal(("", ""), await slot.TargetAsync(w.Saved, w.Secrets));
        Assert.DoesNotContain(ServerKey, w.Memory.Values.Values);
    }

    /// <summary>Gewollt (docs/settings-format.md, „Erweitert“): ein fester Anbieter hinter einer eigenen Adresse, z. B. Firmen-Proxy.</summary>
    [AvaloniaTheory]
    [MemberData(nameof(Slots))]
    public async Task An_own_address_for_a_fixed_provider_keeps_working(string name)
    {
        const string proxy = "https://ki-proxy.example.test/v1";
        var slot = new AccessSlot(name);
        using var w = new Window(slot.Saved("openai", ""));
        w.Memory.Values[name] = CloudKey;
        await w.Vm.LoadKeysAsync();

        slot.TypeAddress(w.Vm, proxy);
        w.Vm.Language = w.Vm.Languages.Single(c => c.Value == "en");
        await w.Vm.Pending;

        Assert.Equal((proxy, CloudKey), await slot.TargetAsync(w.Saved, w.Secrets));
        Assert.True(slot.Field(w.Vm).IsSet);
    }

    /// <summary>Alte Einstellungen mit stehen gebliebener Adresse: nicht umschreiben, aber zeigen, wohin es wirklich geht.</summary>
    [AvaloniaTheory]
    [MemberData(nameof(Slots))]
    public async Task A_saved_address_of_a_fixed_provider_is_shown_and_not_rewritten(string name)
    {
        var slot = new AccessSlot(name);
        using var w = new Window(slot.Saved("openai", Server));
        w.Memory.Values[name] = CloudKey;
        var recognition = new RecognitionPageViewModel(w.Vm);
        var text = new TextPageViewModel(w.Vm);

        w.Vm.Language = w.Vm.Languages.Single(c => c.Value == "en");
        await w.Vm.Pending;

        Assert.Equal((Server, CloudKey), await slot.TargetAsync(w.Saved, w.Secrets));
        Assert.True(name switch
        {
            SecretNames.Stt => recognition.AdvancedOpen,
            SecretNames.SttFallback => recognition.FallbackAdvancedOpen,
            SecretNames.Llm => text.AdvancedOpen,
            _ => text.FallbackAdvancedOpen,
        });
    }

    /// <summary>„wie Erkennung“ schickt den KI-Key bei „Verbindung testen“ an den Anbieter der Erkennung.</summary>
    [AvaloniaFact]
    public async Task The_llm_key_does_not_follow_to_the_provider_of_the_recognition()
    {
        var s = new WhisperLoomSettings();
        s.Stt.ProviderId = "openai";
        s.Llm.ProviderId = "groq";
        using var w = new Window(s);
        w.Memory.Values[SecretNames.Llm] = CloudKey;
        await w.Vm.LoadKeysAsync();

        w.Vm.LlmProvider = w.Vm.LlmProviders.Single(c => c.Value == LlmSettings.Same);
        await w.Vm.Pending;
        await w.Vm.LlmKey.CheckCommand.ExecuteAsync(null);

        Assert.Equal(("openai", "", null), w.Checker.Last);
        Assert.False(w.Memory.Values.ContainsKey(SecretNames.Llm));
    }

    [AvaloniaFact]
    public async Task With_same_as_recognition_a_new_recognition_provider_does_not_get_the_llm_key()
    {
        var s = new WhisperLoomSettings();
        s.Stt.ProviderId = "openai";
        using var w = new Window(s);
        w.Memory.Values[SecretNames.Llm] = CloudKey;
        await w.Vm.LoadKeysAsync();

        w.Vm.SttProvider = w.Vm.SttProviders.Single(c => c.Value == "groq");
        await w.Vm.Pending;
        await w.Vm.LlmKey.CheckCommand.ExecuteAsync(null);

        Assert.Equal(("groq", "", null), w.Checker.Last);
    }

    /// <summary>„Rückgängig“ und eine angefangene Eingabe gehören zum vorigen Anbieter.</summary>
    [AvaloniaFact]
    public async Task Undo_and_a_half_typed_key_end_with_the_switch()
    {
        var slot = new AccessSlot(SecretNames.Stt);
        using var w = new Window(slot.Saved("custom", Server));
        w.Memory.Values[slot.Key] = ServerKey;
        await w.Vm.LoadKeysAsync();
        await w.Vm.SttKey.DeleteCommand.ExecuteAsync(null);
        Assert.True(w.Vm.SttKey.CanUndo);

        slot.Choose(w.Vm, "openai");
        await w.Vm.Pending;
        await w.Vm.SttKey.UndoCommand.ExecuteAsync(null);
        Assert.Empty(w.Memory.Values);

        w.Vm.SttKey.ReplaceCommand.Execute(null);
        w.Vm.SttKey.NewValue = CloudKey;
        slot.Choose(w.Vm, "groq");
        await w.Vm.Pending;
        await w.Vm.SttKey.SaveKeyCommand.ExecuteAsync(null);
        Assert.Empty(w.Memory.Values);
    }

    /// <summary>„Vom Server laden“ schickt den Key des Zugangs mit: nur den, der zur Auswahl gehört.</summary>
    [AvaloniaFact]
    public async Task Loading_models_right_after_the_switch_uses_no_old_key()
    {
        await using var server = new WhisperLoom.Core.Tests.Support.FakeServer();
        var seen = new List<string>();
        server.Map("/v1/models", r =>
        {
            seen.Add(r.Header("Authorization") ?? "");
            return new WhisperLoom.Core.Tests.Support.FakeResponse(200, """{"data":[{"id":"m1"}]}""");
        });
        var slot = new AccessSlot(SecretNames.Stt);
        using var w = new Window(slot.Saved("openai", ""));
        w.Memory.Values[slot.Key] = CloudKey;
        await w.Vm.LoadKeysAsync();
        var page = new RecognitionPageViewModel(w.Vm);

        slot.Choose(w.Vm, "custom");
        slot.TypeAddress(w.Vm, server.Url("/v1"));
        await page.SttModelPicker.LoadCommand.ExecuteAsync(null);

        Assert.DoesNotContain(CloudKey, Assert.Single(seen), StringComparison.Ordinal);
    }

    /// <summary>Bei einem Eintrag ist das Key-Feld zu: Die Zeile darunter sagt, dass der bisherige Key nicht mitkommt.</summary>
    [AvaloniaFact]
    public async Task Switching_to_an_entry_says_that_the_key_stays_behind()
    {
        var slot = new AccessSlot(SecretNames.Stt);
        var s = slot.Saved("openai", "");
        s.Providers.Custom.Add(new CustomProvider { Id = "labor", Name = "Labor", BaseUrl = Server, KeyOptional = true });
        using var w = new Window(s);
        w.Memory.Values[slot.Key] = CloudKey;
        await w.Vm.LoadKeysAsync();

        slot.Choose(w.Vm, "custom:labor");
        await w.Vm.Pending;
        Assert.Equal("Key_OtherProviderEntry", w.Vm.SttKeyHint);
        Assert.Equal((Server, ""), await slot.TargetAsync(w.Saved, w.Secrets));
        Assert.Empty(w.Memory.Values);

        slot.Choose(w.Vm, "openai");
        await w.Vm.Pending;
        Assert.Equal((OpenAi, CloudKey), await slot.TargetAsync(w.Saved, w.Secrets));
        slot.Field(w.Vm).DeleteCommand.Execute(null);
        slot.Choose(w.Vm, "custom:labor");
        Assert.Equal("Key_AtEntry", w.Vm.SttKeyHint); // kein Key, nichts zu melden
    }

    /// <summary>
    /// Unter Firmen-Verwaltung gibt die Ablage einen eigenen Key frei, sobald der Nutzer Anbieter und Adresse selbst gewählt hat.
    /// Der Wechsel zählt als solche Wahl und darf den Key des alten Anbieters trotzdem nicht freigeben.
    /// </summary>
    [AvaloniaFact]
    public async Task Under_company_management_the_own_key_does_not_follow_the_switch()
    {
        var slot = new AccessSlot(SecretNames.Stt);
        var s = slot.Saved("openai", "");
        s.Management.ServerUrl = "https://wl.example.com";
        s.Management.State = "approved";
        var policy = new PolicySettings
        {
            Defaults = new Dictionary<string, System.Text.Json.JsonElement>
            {
                ["stt.providerId"] = System.Text.Json.JsonSerializer.SerializeToElement("custom"),
                ["stt.baseUrl"] = System.Text.Json.JsonSerializer.SerializeToElement(Server),
            },
        };
        var dir = Directory.CreateTempSubdirectory("wl-switch-").FullName;
        try
        {
            var user = new MemorySecretStore();
            ControllerFixture? f = null;
            var store = new WhisperLoom.App.Management.CompanySecretStore(user, new MemorySecretStore(), () => f?.Controller.Settings ?? s, () => policy,
                () => new Dictionary<string, WhisperLoom.App.Management.KeyTarget>(), new WhisperLoom.App.Management.OwnKeyTargets(dir));
            using var w = new Window(s, store, policy);
            f = w.F;
            await TypeKey(slot.Field(w.Vm), CloudKey);
            Assert.Equal((OpenAi, CloudKey), await slot.TargetAsync(w.Saved, store));

            slot.Choose(w.Vm, "groq");
            await w.Vm.Pending;

            Assert.True(WhisperLoom.App.Management.CompanySecretStore.UserChoseTarget(w.Saved, SecretNames.Stt));
            Assert.Equal(("https://api.groq.com/openai/v1", ""), await slot.TargetAsync(w.Saved, store));

            slot.Choose(w.Vm, "openai");
            await w.Vm.Pending;
            Assert.Equal((OpenAi, CloudKey), await slot.TargetAsync(w.Saved, store));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>„Auf Firmenvorgabe zurücksetzen“ beim Anbieter ist auch ein Wechsel: die eigene Adresse geht mit.</summary>
    [AvaloniaTheory]
    [InlineData(null, OpenAi)]
    [InlineData("https://ki-proxy.example.test/v1", "https://ki-proxy.example.test/v1")]
    public async Task Resetting_the_provider_to_the_company_default_drops_the_own_address(string? companyUrl, string expected)
    {
        var slot = new AccessSlot(SecretNames.Stt);
        var defaults = new Dictionary<string, System.Text.Json.JsonElement>
        {
            ["stt.providerId"] = System.Text.Json.JsonSerializer.SerializeToElement("openai"),
        };
        if (companyUrl is not null)
        {
            defaults["stt.baseUrl"] = System.Text.Json.JsonSerializer.SerializeToElement(companyUrl);
        }
        var policy = new PolicySettings { Defaults = defaults };
        using var w = new Window(slot.Saved("custom", Server), policy: policy);
        w.Memory.Values[slot.Key] = ServerKey;

        await w.Vm.ResetToDefaultAsync("stt.providerId", new PolicyManagedSource(policy, () => w.Saved));

        Assert.Equal("openai", w.Saved.Stt.ProviderId);
        Assert.Equal((expected, ""), await slot.TargetAsync(w.Saved, w.Secrets));
    }

    /// <summary>
    /// Die Adresse ist gesperrt, der Anbieter nur eine Vorgabe: Zurücksetzen wechselt den Anbieter und lässt die Adresse stehen.
    /// Vorher blieb alles, wie es war, nur der Key war gelöscht, und das Fenster meldete „Gespeichert“.
    /// </summary>
    [AvaloniaTheory]
    [MemberData(nameof(Slots))]
    public async Task Resetting_the_provider_keeps_a_locked_address(string name)
    {
        var slot = new AccessSlot(name);
        var section = name switch
        {
            SecretNames.Stt => "stt",
            SecretNames.SttFallback => "sttFallback",
            SecretNames.Llm => "llm",
            _ => "llmFallback",
        };
        var policy = new PolicySettings
        {
            Locked = [section + ".baseUrl"],
            Defaults = new Dictionary<string, System.Text.Json.JsonElement>
            {
                [section + ".providerId"] = System.Text.Json.JsonSerializer.SerializeToElement("openai"),
            },
        };
        using var w = new Window(slot.Saved("custom", Server), policy: policy);
        w.Memory.Values[slot.Key] = ServerKey;

        await w.View.Shell!.ResetToDefaultAsync(section + ".providerId"); // wie der Knopf an der Zeile, samt neuer Arbeitskopie

        Assert.Equal(("openai", Server), (ProviderOf(w.Saved, name), slot.Address(w.Vm)));
        Assert.Equal((Server, ""), await slot.TargetAsync(w.Saved, w.Secrets)); // der Key gehörte zum eigenen Server
        Assert.Equal((Loc.Instance["Key_ResetRemoved"], true), (w.View.Shell.SaveNotice, w.View.Shell.SaveFailed));
    }

    /// <summary>Gegenstück: Ohne gespeicherten Key fällt keiner weg, also bleibt es bei „Gespeichert“.</summary>
    [AvaloniaFact]
    public async Task Resetting_the_provider_without_a_key_reports_no_lost_key()
    {
        var policy = new PolicySettings
        {
            Locked = ["stt.baseUrl"],
            Defaults = new Dictionary<string, System.Text.Json.JsonElement>
            {
                ["stt.providerId"] = System.Text.Json.JsonSerializer.SerializeToElement("openai"),
            },
        };
        using var w = new Window(new AccessSlot(SecretNames.Stt).Saved("custom", Server), policy: policy);

        await w.View.Shell!.ResetToDefaultAsync("stt.providerId");

        Assert.Equal(("openai", Server), (w.Saved.Stt.ProviderId, w.Saved.Stt.BaseUrl));
        Assert.Equal((Loc.Instance["Settings_Saved"], false), (w.View.Shell.SaveNotice, w.View.Shell.SaveFailed));
    }

    private static string ProviderOf(WhisperLoomSettings s, string name) => name switch
    {
        SecretNames.Stt => s.Stt.ProviderId,
        SecretNames.SttFallback => s.SttFallback.ProviderId,
        SecretNames.Llm => s.Llm.ProviderId,
        _ => s.LlmFallback.ProviderId,
    };

    /// <summary>Ein per Provisioning gesperrter Key wird auch für die Vorgabe nicht gelöscht: Es bleibt alles, wie es ist, und die Meldung sagt warum.</summary>
    [AvaloniaFact]
    public async Task Resetting_the_provider_does_not_delete_a_locked_key()
    {
        var slot = new AccessSlot(SecretNames.Stt);
        var policy = new PolicySettings
        {
            Locked = ["secrets.stt"],
            Defaults = new Dictionary<string, System.Text.Json.JsonElement>
            {
                ["stt.providerId"] = System.Text.Json.JsonSerializer.SerializeToElement("openai"),
            },
        };
        using var w = new Window(slot.Saved("custom", Server), policy: policy);
        w.Memory.Values[slot.Key] = ServerKey;

        await w.Vm.ResetToDefaultAsync("stt.providerId", new PolicyManagedSource(policy, () => w.Saved));

        Assert.Equal((Server, ServerKey), await slot.TargetAsync(w.Saved, w.Secrets));
        Assert.Equal((Loc.Instance["Key_LockedTarget"], true), (w.View.Shell!.SaveNotice, w.View.Shell.SaveFailed)); // so sieht es der Nutzer
    }
}
