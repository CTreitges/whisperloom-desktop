using System.Text;
using Avalonia.Headless.XUnit;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Platform.Sidecar;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Local;

namespace WhisperLoom.App.Tests.Local;

/// <summary>
/// Startet ein Begleitprogramm nicht, steht im Log der App sein Name und der Zahlencode, sonst nichts: kein Pfad, kein
/// Benutzername. Je Rechenweg eine Zeile, auch wenn erst Vulkan und dann die CPU scheitert.
/// </summary>
public sealed class SidecarFailureLogTest : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("wl-sidecar-log-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [AvaloniaTheory]
    [InlineData(false, "whisper-server")]
    [InlineData(true, "llama-server")]
    public async Task Startfehler_steht_mit_Programm_und_Zahlencode_im_Log(bool llama, string program)
    {
        var model = Path.Combine(_dir, "eigen.gguf");
        File.WriteAllText(model, "GGUF".PadRight((int)WhisperModels.MinBytes, 'x'));
        var options = new AppOptions(_dir, TestAudio: Path.Combine(_dir, "kein.wav"), OutputFile: Path.Combine(_dir, "aus.txt"),
            SecretPrefix: "WhisperLoom-Test-sidecarlog:", TestTextModel: model);
        var host = await AppHost.CreateAsync(options, f => f(), CancellationToken.None);
        await using var local = host.Local!;
        var settings = host.Controller.Settings;
        settings.Offline.Model = "custom:eigen";
        settings.Offline.CustomModels.Add(new CustomWhisperModel { Name = "eigen", Path = model });
        LocalSettings.Set(settings, new LocalSettings { Backend = "auto", TextEngine = "bundled" });
        foreach (var variant in new[] { SidecarVariant.Vulkan, SidecarVariant.Cpu })
        {
            Break(llama ? local.Bundled.Release.ExePath(variant) : local.Stt.Release.ExePath(variant));
        }

        await Assert.ThrowsAsync<LocalNotAvailableException>(async () =>
        {
            if (llama) await local.Bundled.EnsureServerAsync(CancellationToken.None);
            else await local.Stt.EnsureServerAsync(CancellationToken.None);
        });

        var log = File.Exists(host.Log.FilePath) ? File.ReadAllLines(host.Log.FilePath) : [];
        var lines = log.Where(l => l.Contains(" sidecar.failed ", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, lines.Count);
        Assert.All(lines, l => Assert.Matches($"^\\S+ sidecar\\.failed program={program} code=[1-9][0-9]*$", l));
    }

    /// <summary>Endet das Programm gleich nach dem Start (etwa weil eine Bibliothek fehlt), zählt sein Exit-Code.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Exit_Code_eines_gleich_beendeten_Programms_ist_der_Zahlencode(bool llama)
    {
        var exe = Path.Combine(_dir, OperatingSystem.IsWindows() ? "ende.cmd" : "ende");
        File.WriteAllText(exe, OperatingSystem.IsWindows() ? "@exit 7\r\n" : "#!/bin/sh\nexit 7\n", Encoding.ASCII);
        MakeExecutable(exe);
        using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false });
        var timeout = TimeSpan.FromSeconds(20);

        var error = await Assert.ThrowsAsync<SidecarStartException>(async () =>
        {
            await using IAsyncDisposable server = llama
                ? await LlamaServerProcess.StartAsync(exe, "modell.gguf", http, gpu: false, timeout, CancellationToken.None)
                : await WhisperServerProcess.StartAsync(exe, "modell.bin", http, noGpu: true, timeout, CancellationToken.None);
        });

        Assert.Equal(7, error.Code);
    }

    /// <summary>Kaputte Exe an der Stelle der installierten; die zweite Datei steht für die Bibliotheken von llama-server.</summary>
    private static void Break(string exe)
    {
        var dir = Path.GetDirectoryName(exe)!;
        Directory.CreateDirectory(dir);
        File.WriteAllText(exe, "kaputt");
        File.WriteAllText(Path.Combine(dir, "bibliothek"), "");
        MakeExecutable(exe);
    }

    private static void MakeExecutable(string file)
    {
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }
}
