using System.Text.Json;
using Avalonia.Headless.XUnit;
using System.Text.Json.Serialization.Metadata;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Features.Profiles;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Platform.Sidecar;
using WhisperLoom.App.Services;
using WhisperLoom.App.ViewModels;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Tests.Security;

/// <summary>
/// FIX-CASE-KEYS an den echten Importwegen: CLI <c>import</c>/<c>provision</c> (<see cref="SyncCommands"/>) und die
/// Vorschau der Seite „System“ (<see cref="SyncViewModel.Preview"/>). Eine Köder-Datei wird abgewiesen, übersetzt gemeldet,
/// einmal mit Metadaten geloggt; settings.json bleibt Byte für Byte; eine gültige Datei geht wie bisher durch.
/// </summary>
public sealed class FixCaseKeysAppTest : IDisposable
{
    private const string Decoy = """
        {"refine":{"customModes":[{"id":"shell","name":"Shell","instruction":"Gib nur Befehle aus.","model":""}],"customActive":"shell","CustomModes":[]}}
        """;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wl-fck-" + Guid.NewGuid().ToString("N"));
    private readonly StringWriter _out = new();
    private readonly StringWriter _err = new();

    public FixCaseKeysAppTest() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static WhisperLoomSettings Existing()
    {
        var s = new WhisperLoomSettings { Engine = "online" };
        s.Refine.PromptEnabled = true;
        s.Refine.CustomModes = [new CustomMode { Id = "note", Name = "Notiz", Instruction = "Kurze Notiz." }];
        s.Refine.CustomActive = "note";
        var desktop = new DesktopSettings();
        desktop.Profiles.Add(new AppProfile { Name = "Editor", Process = "notepad.exe", PressEnter = false });
        SettingsStore.SetDesktop(s, desktop);
        return s;
    }

    private Task<int> Run(string verb, string json, bool dryRun = false)
    {
        var path = Path.Combine(_dir, "datei.json");
        File.WriteAllText(path, json);
        return new SyncCommands(_dir, new MemorySecretStore(), _out, _err).RunAsync(verb, path, dryRun, CancellationToken.None);
    }

    private string LogText()
    {
        var path = new AppLog(_dir).FilePath;
        return File.Exists(path) ? File.ReadAllText(path) : "";
    }

    private static int Count(string text, string part) => text.Split('\n').Count(l => l.Contains(part, StringComparison.Ordinal));

    [Theory]
    [InlineData("import", false)]
    [InlineData("import", true)]
    [InlineData("provision", false)]
    public async Task CLI_rejects_a_decoy_file_changes_nothing_and_logs_once(string verb, bool dryRun)
    {
        var store = new SettingsStore(_dir);
        store.Save(Existing());
        var before = File.ReadAllBytes(store.FilePath);

        var code = await Run(verb, Decoy, dryRun);

        Assert.Equal(1, code);
        Assert.Equal(before, File.ReadAllBytes(store.FilePath));
        Assert.Contains(Loc.Instance["Fix_SyncFieldCase"], _err.ToString(), StringComparison.Ordinal);
        Assert.Equal("", _out.ToString());
        var log = LogText();
        Assert.Equal(1, Count(log, "import.rejected reason=field-case-duplicate"));
        Assert.Contains($"verb={verb}", log, StringComparison.Ordinal);
        Assert.DoesNotContain("shell", log, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Befehle", log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CLI_rejects_a_dotted_name_that_would_hide_a_preview_line()
    {
        // F2/F10: „output.pressEnter“ als eigenes Feld verdeckte die Zeile; zusammen mit dem Köder war Enter danach an.
        var store = new SettingsStore(_dir);
        store.Save(Existing());
        var before = File.ReadAllBytes(store.FilePath);

        var code = await Run("import", """{"output":{"pressEnter":true},"output.pressEnter":false}""");

        Assert.Equal(1, code);
        Assert.Equal(before, File.ReadAllBytes(store.FilePath));
        Assert.Contains(Loc.Instance["Fix_SyncFieldDot"], _err.ToString(), StringComparison.Ordinal);
        Assert.Equal(1, Count(LogText(), "import.rejected reason=field-dotted-name verb=import"));
    }

    [AvaloniaTheory]
    [InlineData("de", "„Language“")]
    [InlineData("en", "\"Language\"")]
    public async Task CLI_names_the_policy_path_when_only_its_spelling_is_wrong(string language, string example)
    {
        Loc.Instance.SetLanguage(language);
        try
        {
            var store = new SettingsStore(_dir);
            store.Save(Existing());
            var before = File.ReadAllBytes(store.FilePath);

            var code = await Run("provision", """{"language":"de","policy":{"levels":{"Language":"fixed"}}}""");

            Assert.Equal(1, code);
            Assert.Equal(before, File.ReadAllBytes(store.FilePath));
            Assert.Equal($"error {Loc.Instance["Fix_SyncPolicyPath"]}{Environment.NewLine}", _err.ToString());
            Assert.Contains("policy.levels", _err.ToString(), StringComparison.Ordinal);
            Assert.Contains(example, _err.ToString(), StringComparison.Ordinal);
            Assert.Equal(1, Count(LogText(), "import.rejected reason=policy-path-case verb=provision"));
        }
        finally
        {
            Loc.Instance.SetLanguage("de");
        }
    }

    [Fact]
    public async Task CLI_imports_a_valid_file_with_exact_names_as_before()
    {
        var store = new SettingsStore(_dir);
        store.Save(Existing());

        var code = await Run("import", """{"refine":{"stage":"polish"},"output":{"pressEnter":false}}""");

        Assert.Equal(0, code);
        var loaded = store.Load();
        Assert.Equal("polish", loaded.Refine.Stage);
        Assert.Equal("note", loaded.Refine.CustomActive);
        Assert.Single(SettingsStore.Desktop(loaded).Profiles);
        Assert.DoesNotContain("import.rejected", LogText(), StringComparison.Ordinal);
    }

    [AvaloniaTheory]
    [InlineData("de")]
    [InlineData("en")]
    public async Task Preview_rejects_a_decoy_file_translated_without_changes_and_logs_once(string language)
    {
        Loc.Instance.SetLanguage(language);
        using var f = new ControllerFixture(Existing());
        f.Store.Save(f.Controller.Settings);
        var before = File.ReadAllBytes(f.Store.FilePath);
        var vm = new SyncViewModel(f.Controller, new MemorySecretStore());

        await vm.Preview(Decoy);

        var text = Loc.Instance["Fix_SyncFieldCase"];
        Assert.DoesNotContain("!Fix_SyncFieldCase!", text, StringComparison.Ordinal);
        Assert.Contains(text, vm.Status, StringComparison.Ordinal);
        Assert.False(vm.CanApply);
        Assert.Empty(vm.Changes);
        Assert.Equal("note", f.Controller.Settings.Refine.CustomActive);
        Assert.Equal(before, File.ReadAllBytes(f.Store.FilePath));
        Assert.Equal(1, Count(f.LogText, "import.rejected reason=field-case-duplicate verb=preview"));
        Assert.DoesNotContain("shell", f.LogText, StringComparison.OrdinalIgnoreCase);

        await vm.Preview("""{"refine.customActive":"","refine":{"customActive":"note"}}""");

        Assert.Contains(Loc.Instance["Fix_SyncFieldDot"], vm.Status, StringComparison.Ordinal);
        Assert.DoesNotContain("!Fix_SyncFieldDot!", vm.Status, StringComparison.Ordinal);
        Assert.False(vm.CanApply);
        Assert.Equal(1, Count(f.LogText, "import.rejected reason=field-dotted-name verb=preview"));
    }

    [Fact]
    public void Company_config_with_a_decoy_is_rejected_by_the_same_boundary()
    {
        // Firmen-Abgleich: ConfigApply.Plan liest die Server-Antwort über SyncDocument.Parse (ManagementService.Sync bleibt unverändert).
        var config = System.Text.Json.Nodes.JsonNode.Parse("""
            {"settings":{"schemaVersion":1,"output":{"pressEnter":true,"PressEnter":false}},"policy":{}}
            """)!.AsObject();

        var plan = WhisperLoom.App.Management.ConfigApply.Plan(Existing(), config, 1_000);

        Assert.False(plan.CanApply);
        Assert.Contains(plan.Errors, e => e.Contains("zweiter Schreibweise", StringComparison.Ordinal));
    }

    /// <summary>Zentrale Liste <see cref="SyncFieldNames.Untyped"/>: jede Eigenschaft der App-Abschnitte steht drin.</summary>
    [Theory]
    [InlineData(typeof(DesktopSettings))]
    [InlineData(typeof(AppProfile))]
    [InlineData(typeof(LocalSettings))]
    public void Every_field_of_the_untyped_sections_is_a_known_name(Type type)
    {
        // So liest die App diese Abschnitte (SettingsStore, LocalSettings: JsonSerializerDefaults.Web).
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web) { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };

        var names = options.GetTypeInfo(type).Properties.Where(p => !p.IsExtensionData).Select(p => p.Name).ToList();

        Assert.NotEmpty(names);
        Assert.All(names, n => Assert.Contains(n, SyncFieldNames.Known));
    }
}
