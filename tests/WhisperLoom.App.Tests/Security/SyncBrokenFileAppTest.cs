using Avalonia.Headless.XUnit;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;
using WhisperLoom.App.ViewModels;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.Security;

/// <summary>
/// Todo 01a2a0b7 an den echten Wegen: Eine Datei mit leerem Listeneintrag oder halbem Zeichenpaar ergibt bei <c>import</c>,
/// <c>provision</c> und in der Vorschau eine übersetzte Meldung statt eines Absturzes; geschrieben wird nichts.
/// </summary>
public sealed class SyncBrokenFileAppTest : IDisposable
{
    private const string EmptyProvider = """{"providers":{"custom":[null]}}""";
    private const string EmptyMode = """{"refine":{"customModes":[null]}}""";
    private const string HalfValue = """{"neu":"\ud800"}""";
    private const string HugeNumber = """{"desktop":{"stageFontSize":1e99999999999}}""";
    private const string HalfName = """{"neu":{"\ud800":1}}""";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wl-broken-" + Guid.NewGuid().ToString("N"));

    public SyncBrokenFileAppTest() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Theory]
    [InlineData("import", EmptyProvider, "Fix_SyncEmptyEntry")]
    [InlineData("import", EmptyMode, "Fix_SyncEmptyEntry")]
    [InlineData("import", HalfValue, "Fix_SyncBrokenText")]
    [InlineData("import", HalfName, "Fix_SyncBrokenText")]
    [InlineData("import", HugeNumber, "Fix_SyncNumber")]
    [InlineData("provision", EmptyProvider, "Fix_SyncEmptyEntry")]
    [InlineData("provision", EmptyMode, "Fix_SyncEmptyEntry")]
    [InlineData("provision", HalfValue, "Fix_SyncBrokenText")]
    [InlineData("provision", HalfName, "Fix_SyncBrokenText")]
    [InlineData("provision", HugeNumber, "Fix_SyncNumber")]
    public async Task Command_reports_the_broken_file_and_writes_nothing(string verb, string json, string key)
    {
        var store = new SettingsStore(_dir);
        store.Save(new WhisperLoomSettings { Engine = "online" });
        var before = File.ReadAllBytes(store.FilePath);
        var path = Path.Combine(_dir, "datei.json");
        File.WriteAllText(path, json);
        var output = new StringWriter();
        var errors = new StringWriter();

        var code = await new SyncCommands(_dir, new MemorySecretStore(), output, errors).RunAsync(verb, path, false, CancellationToken.None);

        Assert.Equal((1, "error " + Loc.Instance[key], ""), (code, errors.ToString().Trim(), output.ToString()));
        Assert.Equal(before, File.ReadAllBytes(store.FilePath));
    }

    [AvaloniaTheory]
    [InlineData("de")]
    [InlineData("en")]
    public async Task Preview_reports_the_broken_file_translated(string language)
    {
        Loc.Instance.SetLanguage(language);
        using var f = new ControllerFixture();
        var vm = new SyncViewModel(f.Controller, new MemorySecretStore());
        foreach (var (json, key) in new[]
        {
            (EmptyProvider, "Fix_SyncEmptyEntry"), (EmptyMode, "Fix_SyncEmptyEntry"), (HalfValue, "Fix_SyncBrokenText"), (HalfName, "Fix_SyncBrokenText"),
            (HugeNumber, "Fix_SyncNumber"),
        })
        {
            await vm.Preview(json);

            Assert.Equal(Loc.Instance["Sync_Invalid"] + " " + Loc.Instance[key], vm.Status);
            Assert.DoesNotContain("!" + key + "!", vm.Status, StringComparison.Ordinal);
            Assert.False(vm.CanApply);
            Assert.Empty(vm.Changes);
        }
    }
}
