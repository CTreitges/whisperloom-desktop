using System.Reflection;
using System.Text;
using WhisperLoom.App.Updates;

namespace WhisperLoom.App.Tests.Security;

/// <summary>
/// Die echte <c>WhisperLoom.exe</c> (WinExe, startet ohne Konsole) aus einem Konsolenfenster: Die Ausgabe steht im Fenster,
/// Umleitung und Pipe bleiben, und fremder Text bringt auch auf diesem Weg keine Escape-Folge ins Terminal. Das Fenster ist eine
/// Pseudokonsole mit Codepage 850. Die DLL über <c>dotnet</c> hat ihre Konsole von Anfang an (<see cref="CliSafeOutputTest"/>).
/// </summary>
public sealed class ConsoleWindowTest : IDisposable
{
    private const string Evil = "←[8m•";

    private static readonly string Version = $"WhisperLoom {AppVersion.Current}";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wl-console-" + Guid.NewGuid().ToString("N"));

    public ConsoleWindowTest() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    /// <summary>
    /// Führt <paramref name="commands"/> nacheinander aus und liefert das Bild des Fensters; <c>{exe}</c> ist die App. Am Ende steht
    /// „FERTIG“. In <c>cmd /c</c> wartet die Shell auf jede Exe, sonst käme die Ausgabe nach dem Ende.
    /// </summary>
    private static async Task<string> InConsoleAsync(params string[] commands)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Konsolenfenster und Pseudokonsole gibt es nur unter Windows");
        var exe = Path.Combine(AppContext.BaseDirectory, "WhisperLoom.exe");
        Assert.True(File.Exists(exe), "WhisperLoom.exe fehlt neben den Tests");
        var line = string.Join(" & ", commands.Select(c => c.Replace("{exe}", $"\"{exe}\"", StringComparison.Ordinal)));
        var screen = await PseudoConsole.RunAsync($"cmd.exe /d /s /c \"chcp 850 & {line} & echo FERTIG\"", TestContext.Current.CancellationToken);
        Assert.Contains("FERTIG", screen, StringComparison.Ordinal);
        return screen;
    }

    /// <summary>
    /// Nach <c>toggle</c> ohne laufende Instanz setzt <c>ParentConsole.Release</c> die gemerkten Handles wieder ein: nur solche mit
    /// Ziel, nie das ungültige, das die Shell übergeben hat. Unter dieser Nummer könnte inzwischen etwas anderes offen sein.
    /// Geprüft ist nur die Auswahl der Handles, nicht <c>Release</c> selbst.
    /// </summary>
    [Fact]
    public void Only_a_handle_with_a_target_is_kept()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Handles der Konsole gibt es nur unter Windows");
        var usable = typeof(Program).Assembly.GetType("WhisperLoom.App.Cli.ParentConsole")!.GetMethod("Usable", BindingFlags.NonPublic | BindingFlags.Static);
        Assert.NotNull(usable);
        nint Usable(nint handle) => (nint)usable.Invoke(null, [handle])!;
        using var file = new FileStream(Path.Combine(_dir, "ziel.txt"), FileMode.Create);
        var open = file.SafeFileHandle.DangerousGetHandle();

        Assert.Equal(open, Usable(open));
        Assert.Equal(0, Usable(0));
        Assert.Equal(0, Usable(-1));
        Assert.Equal(0, Usable(0x7FFFFFF0)); // vergibt Windows nie: wie ein veraltetes Handle
    }

    [Fact]
    public async Task Output_and_errors_appear_in_the_window_without_escape_sequences()
    {
        var screen = await InConsoleAsync("{exe} --version", $"{{exe}} --Büß{Evil}ENDE");

        Assert.Contains(Version, screen, StringComparison.Ordinal); // stdout
        Assert.Contains("Unbekannter Schalter: --Büß?[8m?ENDE", screen, StringComparison.Ordinal); // stderr
        Assert.DoesNotContain("\u001b[8m", screen, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Redirected_output_goes_to_the_file_in_utf8_and_not_to_the_window()
    {
        var (output, error) = (Path.Combine(_dir, "out.txt"), Path.Combine(_dir, "err.txt"));

        var screen = await InConsoleAsync($"{{exe}} --help > \"{output}\"", $"{{exe}} --Büß 2> \"{error}\"");

        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        var ct = TestContext.Current.CancellationToken;
        Assert.Contains("<präfix>", utf8.GetString(await File.ReadAllBytesAsync(output, ct)), StringComparison.Ordinal);
        Assert.StartsWith("Unbekannter Schalter: --Büß" + Environment.NewLine, utf8.GetString(await File.ReadAllBytesAsync(error, ct)), StringComparison.Ordinal);
        Assert.DoesNotContain("Aufruf: WhisperLoom", screen, StringComparison.Ordinal); // steht nur in den Dateien
        Assert.DoesNotContain("Unbekannter Schalter", screen, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_pipe_still_gets_the_output()
    {
        var file = Path.Combine(_dir, "pipe.txt");

        var screen = await InConsoleAsync($"{{exe}} --version | findstr WhisperLoom > \"{file}\"");

        Assert.Equal(Version, (await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken)).Trim());
        Assert.DoesNotContain(Version, screen, StringComparison.Ordinal);
    }

    /// <summary>
    /// <c>key set</c> liest den Wert von stdin: aus der Pipe, aber nie von der Konsole (dort liest schon die Shell). Käme die Eingabe von der
    /// Konsole, wartete der Befehl bis zum Zeitlimit. Ein leerer Wert wird abgelehnt, es entsteht kein Eintrag.
    /// </summary>
    [Fact]
    public async Task Key_set_reads_the_pipe_and_never_the_window()
    {
        var set = $"{{exe}} key set stt --secret-prefix WhisperLoomTest: --data-dir \"{_dir}\"";

        var screen = await InConsoleAsync($"echo.| {set} && echo GESETZT-1", $"{set} && echo GESETZT-2");

        Assert.True(screen.Split("Leerer Key").Length > 2, screen); // beide Befehle kamen bis zur Prüfung des Werts
        Assert.DoesNotContain("GESETZT-1", screen, StringComparison.Ordinal);
        Assert.DoesNotContain("GESETZT-2", screen, StringComparison.Ordinal);
        Assert.DoesNotContain("ok set", screen, StringComparison.Ordinal);
    }
}
