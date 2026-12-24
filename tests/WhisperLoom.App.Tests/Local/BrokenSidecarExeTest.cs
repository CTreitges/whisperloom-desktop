using System.Runtime.InteropServices;
using WhisperLoom.App.Platform.Sidecar;

namespace WhisperLoom.App.Tests.Local;

/// <summary>
/// Nr. 143: Eine kaputte Exe des Begleitprozesses endet in <see cref="SidecarStartException"/>, ohne Windows-Fenster.
/// Der Fehlermodus wird vom Aufrufer geerbt (eine Shell kann ihn schon gesetzt haben), darum stellt jeder Test ihn auf 0.
/// Ohne den Fix öffnen die Fälle mit kaputter Datei ein Fenster und scheitern an der Zeitgrenze, statt zu hängen.
/// </summary>
public sealed class BrokenSidecarExeTest : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("wl-broken-exe-");
    private readonly uint _modeBefore;

    public BrokenSidecarExeTest()
    {
        if (!OperatingSystem.IsWindows()) return;
        _modeBefore = GetErrorMode();
        SetErrorMode(0);
    }

    public void Dispose()
    {
        if (OperatingSystem.IsWindows()) SetErrorMode(_modeBefore);
        try
        {
            _dir.Delete(recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Ohne den Fix hält das offene Fenster die Datei noch.
        }
    }

    /// <summary>Text statt Programm und ein DOS-Kopf ohne Windows-Teil: beide meldet Windows sonst als „16-Bit-Anwendung“.</summary>
    [Theory]
    [InlineData(false, "kaputt")]
    [InlineData(true, "kaputt")]
    [InlineData(false, "MZkaputt")]
    [InlineData(true, "MZkaputt")]
    public async Task Kaputte_Exe_wird_ohne_Fenster_als_Fehler_gemeldet(bool llama, string content)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Fehlerfenster gibt es nur unter Windows");
        var exe = Exe(llama);
        File.WriteAllText(exe, content.PadRight(512, '\0'));

        var error = await StartAsync(exe, llama).WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);

        Assert.IsType<SidecarStartException>(error);
    }

    /// <summary>
    /// Der Modus muss am Prozess hängen: Nur so erbt ihn der Begleitprozess, dessen eigenes Fenster (fehlende Bibliothek)
    /// sonst offen bliebe. Ein schon gesetztes Flag bleibt erhalten. Die Exe fehlt hier ganz, das zeigt auch ohne den Fix
    /// kein Fenster.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Start_setzt_den_vererbbaren_Fehlermodus_und_nur_diesen(bool llama)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Den Fehlermodus gibt es nur unter Windows");
        SetErrorMode(0x8000); // SEM_NOOPENFILEERRORBOX als bisheriger Modus

        var error = await StartAsync(Exe(llama), llama).WaitAsync(TimeSpan.FromSeconds(15), TestContext.Current.CancellationToken);

        Assert.IsType<SidecarStartException>(error);
        Assert.Equal(0x8001u, GetErrorMode()); // dazu nur SEM_FAILCRITICALERRORS; Abstürze bleiben sichtbar
    }

    private string Exe(bool llama) => Path.Combine(_dir.FullName, llama ? "llama-server.exe" : "whisper-server.exe");

    /// <summary>Auf einem eigenen Thread, weil <c>Process.Start</c> ohne den Fix bis zum Klick blockiert.</summary>
    private static Task<Exception?> StartAsync(string exe, bool llama) => Task.Run(async () =>
    {
        using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false });
        var timeout = TimeSpan.FromSeconds(5);
        return await Record.ExceptionAsync(async () =>
        {
            await using IAsyncDisposable server = llama
                ? await LlamaServerProcess.StartAsync(exe, "modell.gguf", http, gpu: false, timeout, CancellationToken.None)
                : await WhisperServerProcess.StartAsync(exe, "modell.bin", http, noGpu: true, timeout, CancellationToken.None);
        });
    });

#pragma warning disable SYSLIB1054 // eigene Bindung: der Test läuft so auch gegen den Stand ohne den Fix
    [DllImport("kernel32.dll")]
    private static extern uint GetErrorMode();

    [DllImport("kernel32.dll")]
    private static extern uint SetErrorMode(uint mode);
#pragma warning restore SYSLIB1054
}
