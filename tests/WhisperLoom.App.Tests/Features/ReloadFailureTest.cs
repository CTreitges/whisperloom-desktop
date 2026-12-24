using System.Reflection;
using Avalonia.Headless.XUnit;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Services;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;
using WhisperLoom.Core.Testing;

namespace WhisperLoom.App.Tests.Features;

/// <summary>
/// Scheitert <c>reload</c> der laufenden App, gelten Einstellungen und Richtlinie zusammen weiter wie vorher. Eine Richtlinie, die
/// sich gerade nicht lesen lässt, heißt dabei nicht „keine Richtlinie“: Sonst fielen alle Sperren der IT weg.
/// </summary>
public sealed class ReloadFailureTest : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wl-reloadfail-" + Guid.NewGuid().ToString("N"));

    public ReloadFailureTest() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static PolicySettings Lock(params string[] paths) => new() { Locked = paths };

    private AppHost Host() => new(new AppOptions(_dir), new MemorySecretStore(), _ => new FakeDictationPipeline(), new FakeRecorder(), new CaptureSink());

    /// <summary>Stand der Dateien nach <c>provision</c> bzw. <c>import</c> eines zweiten Prozesses.</summary>
    private void Write(string vocabulary, PolicySettings policy, bool history = true)
    {
        var settings = new WhisperLoomSettings();
        settings.Stt.Vocabulary = vocabulary;
        settings.History.Enabled = history;
        new SettingsStore(_dir).Save(settings);
        new PolicyStore(_dir).Save(policy, settings);
    }

    private static void Same(AppHost host, string vocabulary, string locked, string free)
    {
        var c = host.Controller;
        Assert.Equal((vocabulary, true, false), (c.Settings.Stt.Vocabulary, c.Policy.IsLocked(locked), c.Policy.IsLocked(free)));
    }

    [AvaloniaFact]
    public async Task If_saving_fails_the_old_policy_stays_with_the_old_settings()
    {
        Write("alt", Lock("stt.model"));
        var host = Host();
        Write("neu", Lock("refine.stage"));
        Directory.CreateDirectory(Path.Combine(_dir, "settings.json.tmp")); // hier schreibt das Speichern zuerst hin

        Assert.Equal("error", (await host.ExecuteAsync("reload", [])).Message);
        Same(host, "alt", "stt.model", "refine.stage");

        Directory.Delete(Path.Combine(_dir, "settings.json.tmp"));
        Assert.Equal("reloaded", (await host.ExecuteAsync("reload", [])).Message);
        Same(host, "neu", "refine.stage", "stt.model");
    }

    [AvaloniaFact]
    public async Task If_only_clearing_the_history_fails_settings_and_policy_are_both_new()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Linux löscht auch eine geöffnete Datei.");
        Write("alt", Lock("stt.model"));
        var host = Host();
        var folder = Directory.CreateDirectory(Path.Combine(_dir, "history")).FullName;
        Write("neu", Lock("refine.stage"), history: false);

        using (new FileStream(Path.Combine(folder, "offen.txt"), FileMode.Create, FileAccess.Write, FileShare.None))
        {
            Assert.Equal("error", (await host.ExecuteAsync("reload", [])).Message);
        }

        Same(host, "neu", "refine.stage", "stt.model");
    }

    /// <summary>Während das Leeren wartet, speichert ein anderer Weg (Einstellungsfenster, Abgleich): Die neuen Sperren bleiben trotzdem.</summary>
    [AvaloniaFact]
    public async Task A_save_while_clearing_the_history_waits_does_not_bring_the_old_policy_back()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Linux löscht auch eine geöffnete Datei.");
        Write("alt", Lock("stt.model"));
        var host = Host();
        var folder = Directory.CreateDirectory(Path.Combine(_dir, "history")).FullName;
        Write("neu", Lock("refine.stage"), history: false);
        var gate = (SemaphoreSlim)host.History.GetType().GetField("gate", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(host.History)!;
        await gate.WaitAsync(TestContext.Current.CancellationToken); // wie eine laufende Abfrage des Verlaufs

        using (new FileStream(Path.Combine(folder, "offen.txt"), FileMode.Create, FileAccess.Write, FileShare.None))
        {
            var reload = host.ExecuteAsync("reload", []);
            Assert.False(reload.IsCompleted);
            var other = SettingsJson.Deserialize(SettingsJson.Serialize(host.Controller.Settings));
            other.Stt.Vocabulary = "danach";
            await host.Controller.ApplySettingsAsync(other);
            gate.Release();
            Assert.Equal("error", (await reload).Message);
        }

        Same(host, "danach", "refine.stage", "stt.model");
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_policy_that_cannot_be_read_right_now_keeps_the_locks(bool locked)
    {
        Write("alt", Lock("stt.model"));
        var host = Host();
        Write("neu", Lock("refine.stage"));
        var path = new PolicyStore(_dir).FilePath;
        if (!locked)
        {
            File.WriteAllText(path, "{ kaputt");
        }

        using (locked ? new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None) : null)
        {
            Assert.Equal("error", (await host.ExecuteAsync("reload", [])).Message);
        }

        Same(host, "alt", "stt.model", "refine.stage");
    }

    /// <summary>Beim Start gibt es keinen vorigen Stand: Eine kaputte Datei verhindert ihn wie bisher nicht.</summary>
    [AvaloniaFact]
    public void At_startup_a_broken_policy_still_means_none()
    {
        Write("alt", Lock("stt.model"));
        File.WriteAllText(new PolicyStore(_dir).FilePath, "{ kaputt");

        var host = Host();

        Assert.False(host.Controller.Policy.IsActive);
        Assert.Contains("policy status=unreadable", File.ReadAllText(Directory.GetFiles(_dir, "*.log", SearchOption.AllDirectories).Single()), StringComparison.Ordinal);
    }
}
