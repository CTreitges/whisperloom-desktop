using System.Text.Json.Nodes;
using Avalonia.Headless.XUnit;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Management;
using WhisperLoom.App.Views.Tour;
using WhisperLoom.Core.Contracts;

namespace WhisperLoom.App.Tests.Management;

/// <summary>Was <c>provision</c> und <c>key set</c> auf einem Gerät unter Firmen-Verwaltung zu eigenen Keys sagen, stimmt mit der Ablage überein.</summary>
public sealed class KeyReportTest
{
    private const string Own = "test-key-not-real-1";
    private const string Gateway = "https://gateway.firma.example.test/v1";
    private const string Other = "https://anderer.example.test/v1";

    private readonly StringWriter _out = new();
    private readonly StringWriter _err = new();

    /// <summary>Angebundenes Gerät mit eigenem Key; <paramref name="level"/> = Stufe der Adresse, die die Firma setzt.</summary>
    private static async Task<ManagementRig> JoinedAsync(string? level)
    {
        var r = new ManagementRig();
        r.Server.AutoApprove = true;
        r.Server.KeyMode = "distribute";
        r.Server.Secrets = [];
        if (level is not null)
        {
            r.Server.Settings["stt"] = new JsonObject { ["providerId"] = "custom", ["baseUrl"] = Gateway };
            r.Server.Levels["stt.providerId"] = level;
            r.Server.Levels["stt.baseUrl"] = level;
        }
        await r.JoinAsync();
        r.F.Store.Save(r.Settings);
        r.User.Values[SecretNames.Stt] = Own;
        return r;
    }

    private Task<int> Provision(ManagementRig r)
    {
        var path = Path.Combine(r.F.DataDir, "it.json");
        File.WriteAllText(path, $$$"""{"stt":{"providerId":"custom","baseUrl":"{{{Other}}}"},"language":"de"}""");
        return new SyncCommands(r.F.DataDir, r.User, _out, _err).RunAsync("provision", path, false, CancellationToken.None);
    }

    [Fact]
    public async Task Provision_does_not_announce_a_deletion_the_company_lock_prevents()
    {
        using var r = await JoinedAsync("fixed");

        Assert.Equal(0, await Provision(r));

        Assert.Equal(Own, r.User.Values[SecretNames.Stt]);
        Assert.Equal(Gateway, r.F.Store.Load().Stt.BaseUrl);
        Assert.DoesNotContain("secrets.stt", _err.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("key-drop", _out.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Provision_still_announces_a_real_deletion_exactly_once()
    {
        using var r = await JoinedAsync(null);

        Assert.Equal(0, await Provision(r));

        Assert.False(r.User.Values.ContainsKey(SecretNames.Stt));
        Assert.Single(_err.ToString().Split('\n'), l => l.StartsWith("warn secrets.stt: Adresse geändert", StringComparison.Ordinal));
        Assert.Contains("key-drop stt", _out.ToString(), StringComparison.Ordinal);
    }

    [AvaloniaTheory]
    [InlineData("de")]
    [InlineData("en")]
    public async Task Key_set_says_that_the_key_is_stored_when_only_its_target_could_not_be_saved(string language)
    {
        Loc.Instance.SetLanguage(language);
        try
        {
            using var r = await JoinedAsync(null);
            var targets = new OwnKeyTargets(r.F.DataDir).FilePath;
            File.Delete(targets);
            Directory.CreateDirectory(targets); // ein Ordner an der Stelle der Datei: nicht zu ersetzen

            var code = await KeyCommand.RunAsync("set", SecretNames.Stt, () => "test-key-not-real-2", r.User, r.F.DataDir, _out, _err, CancellationToken.None);

            Assert.Equal((1, "test-key-not-real-2"), (code, r.User.Values[SecretNames.Stt]));
            Assert.Contains("ok set stt", _out.ToString(), StringComparison.Ordinal);
            Assert.Equal("error " + Loc.Instance.Format("Fix_KeyTargetNotSaved", SecretNames.Stt), _err.ToString().Trim());
            Assert.DoesNotContain("!Fix_KeyTargetNotSaved!", _err.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            Loc.Instance.SetLanguage("de");
        }
    }

    /// <summary>
    /// CI-Fund (PR #109, Linux, englisches System): Die [Fact] dieser Klasse laufen nicht auf dem Oberflächen-Thread. Stellte ihr
    /// Aufräumen die Sprache um, scheiterte es an einem Fenster, das ein früherer Test offen ließ.
    /// </summary>
    [AvaloniaFact]
    public async Task Cleaning_up_off_the_ui_thread_leaves_the_language_alone()
    {
        Loc.Instance.SetLanguage("en");
        var window = new TourWindow(new TourViewModel(windows: true));
        window.Show();
        try
        {
            await Task.Run(() => ((object)new KeyReportTest() as IDisposable)?.Dispose(), TestContext.Current.CancellationToken);

            Assert.Equal("en", Loc.Instance.Language);
        }
        finally
        {
            window.Close();
            Loc.Instance.SetLanguage("de");
        }
    }
}
