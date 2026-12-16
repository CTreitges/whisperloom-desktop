using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using WhisperLoom.App.Platform.Sidecar;

namespace WhisperLoom.App.Tests.Security;

/// <summary>
/// Sicherheits-Audit 2026-12-09, Befund F8 (Test P5): Ein Begleitprozess gilt nur als gesund, wenn er selbst den Port
/// hält. Das Kind ist hier eine Skript-Attrappe, die nie lauscht; ein anderer Listener im Test antwortet an seiner Stelle.
/// Echter Weg: <c>StartAsync</c> mit echtem Kindprozess und echtem Loopback-Port. Dazu: <c>llama-server</c> bekommt je
/// Start ein eigenes Zufalls-Token über die Umgebung, nie über die Befehlszeile.
/// </summary>
public sealed class SecSidecarTest
{
    /// <summary>Schreibt Token, Argumente und zuletzt den Port neben sich, lauscht nie und endet nach etwa 8 s.</summary>
    private const string WindowsScript =
        "@echo off\r\n>\"%~dp0token.txt\" echo t=%LLAMA_API_KEY%\r\n>\"%~dp0args.txt\" echo %*\r\n" +
        ":next\r\nif \"%~1\"==\"\" goto wait\r\nif \"%~1\"==\"--port\" >\"%~dp0port.txt\" echo %~2\r\nshift\r\ngoto next\r\n" +
        ":wait\r\nping -n 9 127.0.0.1 >nul\r\nexit /b 1\r\n";

    private const string LinuxScript =
        "#!/bin/sh\nd=$(dirname \"$0\")\necho \"t=$LLAMA_API_KEY\" > \"$d/token.txt\"\necho \"$*\" > \"$d/args.txt\"\n" +
        "while [ $# -gt 0 ]; do\n  if [ \"$1\" = \"--port\" ]; then echo \"$2\" > \"$d/port.txt\"; fi\n  shift\ndone\nexec sleep 8\n";

    private sealed record Attempt(Exception? Error, string Token, string Args);

    [Fact]
    public async Task P5_whisper_server_gilt_nicht_als_gesund_wenn_ein_anderer_auf_seinem_Port_antwortet()
    {
        var attempt = await StartWithForeignListenerAsync(llama: false);

        AssertForeignPort(attempt);
    }

    [Fact]
    public async Task P5_llama_server_gilt_nicht_als_gesund_wenn_ein_anderer_auf_seinem_Port_antwortet()
    {
        var attempt = await StartWithForeignListenerAsync(llama: true);

        AssertForeignPort(attempt);
    }

    /// <summary>Der Start scheitert an der Besitz-Prüfung, nicht daran, dass die Attrappe von selbst endet.</summary>
    private static void AssertForeignPort(Attempt attempt)
    {
        var error = Assert.IsType<SidecarStartException>(attempt.Error);
        Assert.Contains("gehört nicht dem eigenen Prozess", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Llama_server_bekommt_je_Start_ein_eigenes_Zufalls_Token_nur_ueber_die_Umgebung()
    {
        var first = await StartWithForeignListenerAsync(llama: true);
        var second = await StartWithForeignListenerAsync(llama: true);

        Assert.Matches("^[0-9a-f]{64}$", first.Token);
        Assert.Matches("^[0-9a-f]{64}$", second.Token);
        Assert.NotEqual(first.Token, second.Token);
        Assert.DoesNotContain(first.Token, first.Args, StringComparison.Ordinal);
        Assert.DoesNotContain("api-key", first.Args, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Startet die Attrappe; sobald sie ihren Port verrät, antwortet der Test selbst darauf mit „gesund“.</summary>
    private static async Task<Attempt> StartWithForeignListenerAsync(bool llama)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var dir = Directory.CreateTempSubdirectory("wl-sec-sidecar-");
        var name = llama ? "llama-server" : "whisper-server";
        var exe = Path.Combine(dir.FullName, OperatingSystem.IsWindows() ? name + ".cmd" : name);
        File.WriteAllText(exe, OperatingSystem.IsWindows() ? WindowsScript : LinuxScript, Encoding.ASCII);
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(exe, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
        using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false });
        var timeout = TimeSpan.FromSeconds(20);

        Task<IAsyncDisposable> start = llama
            ? AsDisposable(LlamaServerProcess.StartAsync(exe, "modell.gguf", http, gpu: false, timeout, limit.Token))
            : AsDisposable(WhisperServerProcess.StartAsync(exe, "modell.bin", http, noGpu: true, timeout, limit.Token));
        var port = await ReadPortAsync(Path.Combine(dir.FullName, "port.txt"), limit.Token);
        // „Jemand anders“ antwortet auf dem Port des Kindes; das Kind selbst lauscht nie.
        var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();
        var other = AnswerHealthAsync(listener, limit.Token);

        IAsyncDisposable? server = null;
        var error = await Record.ExceptionAsync(async () => server = await start);
        if (server is not null)
        {
            await server.DisposeAsync();
        }
        listener.Stop();
        await Record.ExceptionAsync(() => other);

        var token = File.ReadAllText(Path.Combine(dir.FullName, "token.txt")).Trim();
        var args = File.ReadAllText(Path.Combine(dir.FullName, "args.txt")).Trim();
        try
        {
            dir.Delete(recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Aufräumen ist Kür: die Attrappe kann den Ordner noch kurz halten.
        }
        return new Attempt(error, token.StartsWith("t=", StringComparison.Ordinal) ? token[2..] : token, args);
    }

    private static async Task<IAsyncDisposable> AsDisposable<T>(Task<T> start)
        where T : IAsyncDisposable => await start;

    private static async Task<int> ReadPortAsync(string file, CancellationToken ct)
    {
        while (true)
        {
            try
            {
                if (File.Exists(file) && int.TryParse(File.ReadAllText(file).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var port))
                {
                    return port;
                }
            }
            catch (IOException)
            {
            }
            await Task.Delay(50, ct);
        }
    }

    private static async Task AnswerHealthAsync(TcpListener listener, CancellationToken ct)
    {
        const string body = "{\"status\":\"ok\"}";
        var response = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}");
        while (!ct.IsCancellationRequested)
        {
            using var client = await listener.AcceptTcpClientAsync(ct);
            var stream = client.GetStream();
            var buffer = new byte[4096];
            _ = await stream.ReadAsync(buffer, ct);
            await stream.WriteAsync(response, ct);
        }
    }
}
