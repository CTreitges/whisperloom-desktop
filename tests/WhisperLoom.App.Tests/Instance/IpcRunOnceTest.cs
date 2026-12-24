using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;
using Avalonia.Headless.XUnit;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Instance;
using WhisperLoom.Core.Testing;

namespace WhisperLoom.App.Tests.Instance;

/// <summary>
/// WL-IPC: Ein Befehl über die Befehlszeile läuft genau einmal. Jede Antwort trägt den Status mit dem letzten Text; war
/// der lang, galt die Antwort als „keine Instanz“ und <see cref="Program.Forward"/> schickte den Befehl bis zu 50-mal
/// (je ein bezahlter Modellaufruf), <c>status --json</c> meldete die laufende App als beendet. Wiederholt wird nur,
/// solange keine Verbindung zustande kommt. Schleife, Protokoll, Server und Verbindung sind echt.
/// </summary>
public sealed class IpcRunOnceTest
{
    /// <summary>Etwa 20 Minuten Diktat; mit Umlauten, die im JSON je sechs Bytes brauchen.</summary>
    private static readonly string LongText = string.Concat(Enumerable.Repeat("Größe prüfen. ", 1_500));

    private static InstanceEndpoint Endpoint(string name) =>
        new(Path.Combine(Path.GetTempPath(), $"wl-once-{name}-" + Guid.NewGuid().ToString("N")));

    private static CliRequest Request(InstanceEndpoint endpoint, string verb, bool json = false) =>
        new(verb, [], new AppOptions(endpoint.DataDir), json);

    /// <summary>Der Text steht viermal im Status (<see cref="AppHost.StatusAsync"/>).</summary>
    private static JsonObject Status(string text) => new()
    {
        ["running"] = true,
        ["state"] = "idle",
        ["lastRaw"] = text,
        ["lastResult"] = text,
        ["history"] = new JsonObject { ["latest"] = new JsonObject { ["raw"] = text, ["text"] = text } },
    };

    /// <summary>Ruft die Schleife der CLI auf wie <see cref="Program.Main"/>, mit eigener Ausgabe.</summary>
    private static Task<(int? Code, string Output, string Error)> ForwardAsync(InstanceEndpoint endpoint, CliRequest request,
        int attempts, TimeSpan? answerTimeout = null) => Task.Run(() =>
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = Program.Forward(endpoint, request, attempts, output, error, answerTimeout);
        return (code, output.ToString().Trim(), error.ToString().Trim());
    });

    private static void AssertHonest(string verb, (int? Code, string Output, string Error) result)
    {
        Assert.Equal(1, result.Code); // nicht null: das hieße „läuft nicht“ bzw. „noch einmal“
        Assert.Equal("", result.Output);
        Assert.Contains("nicht wiederholt", result.Error, StringComparison.Ordinal);
        // Nach import, provision und join geht noch ein „reload“ hinaus: die Meldung sagt, welcher Befehl gemeint ist.
        Assert.Contains($"„{verb}“", result.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("toggle")]
    [InlineData("start")]
    [InlineData("process-selection")]
    [InlineData("show")]
    public async Task A_command_with_a_long_answer_runs_exactly_once(string verb)
    {
        var endpoint = Endpoint("long");
        var executed = 0;
        await using var server = new IpcServer(endpoint, (_, _) =>
        {
            Interlocked.Increment(ref executed);
            return Task.FromResult(new IpcResponse(true, "done", Status(LongText)));
        });
        server.Start();

        var result = await ForwardAsync(endpoint, Request(endpoint, verb), attempts: 5);

        Assert.Equal(1, executed);
        Assert.Equal((0, "done", ""), result);
    }

    [Fact]
    public async Task Status_json_reports_the_running_app_after_a_long_text()
    {
        var endpoint = Endpoint("status");
        await using var server = new IpcServer(endpoint, (_, _) => Task.FromResult(new IpcResponse(true, "status", Status(LongText))));
        server.Start();

        // Der echte Prozess: hier entscheidet Main zwischen „läuft nicht“ (Exit 3) und der Antwort.
        var (code, stdout, stderr) = await RunCliAsync("status", "--json", "--data-dir", endpoint.DataDir);

        Assert.Equal((0, ""), (code, stderr.Trim()));
        var status = JsonNode.Parse(stdout)!;
        Assert.True(status["running"]!.GetValue<bool>());
        Assert.Equal(LongText, status["lastRaw"]!.GetValue<string>());
    }

    /// <summary>Beendet sich, während der Befehl läuft: Die Verbindung endet ohne Antwort.</summary>
    private static IpcServer QuittingServer(InstanceEndpoint endpoint, Action? executed = null)
    {
        IpcServer server = null!;
        server = new IpcServer(endpoint, (_, _) =>
        {
            executed?.Invoke();
            _ = server.DisposeAsync().AsTask();
            return new TaskCompletionSource<IpcResponse>().Task;
        });
        return server;
    }

    /// <summary>Nr. 108: Scheitert der Befehl in der App, nennt auch <c>--json</c> den Grund, auf der Fehlerausgabe.</summary>
    [Fact]
    public async Task A_failed_command_names_the_reason_with_json_too()
    {
        var endpoint = Endpoint("failed-json");
        await using var server = new IpcServer(endpoint, (_, _) => throw new IOException("C:\\geheim"));
        server.Start();

        var result = await ForwardAsync(endpoint, Request(endpoint, "status", json: true), attempts: 5);

        Assert.Equal((1, "{}"), (result.Code, result.Output));
        Assert.Contains(nameof(IOException), result.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("geheim", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Status_json_does_not_claim_the_app_is_gone_when_the_answer_is_missing()
    {
        var endpoint = Endpoint("broken-status");
        await using var server = QuittingServer(endpoint);
        server.Start();

        var (code, stdout, stderr) = await RunCliAsync("status", "--json", "--data-dir", endpoint.DataDir);

        AssertHonest("status", (code, stdout.Trim(), stderr));
    }

    [Fact]
    public async Task Keeps_trying_until_the_instance_listens()
    {
        var endpoint = Endpoint("late");
        var executed = 0;
        await using var server = new IpcServer(endpoint, (_, _) =>
        {
            Interlocked.Increment(ref executed);
            return Task.FromResult(new IpcResponse(true, "done"));
        });

        var forward = ForwardAsync(endpoint, Request(endpoint, "toggle"), attempts: 50);
        // Unter Windows wartet ein einzelner Versuch bis zu einer Sekunde: erst danach zählt die Wiederholung.
        await Task.Delay(1500);
        Assert.False(forward.IsCompleted);
        server.Start();

        Assert.Equal((0, "done", ""), await forward);
        Assert.Equal(1, executed);
    }

    [Fact]
    public async Task Nobody_listening_is_reported_as_no_instance()
    {
        var endpoint = Endpoint("none");

        Assert.Equal((null, "", ""), await ForwardAsync(endpoint, Request(endpoint, "toggle"), attempts: 2));
    }

    [Fact]
    public async Task A_connection_lost_after_sending_is_reported_and_not_repeated()
    {
        var endpoint = Endpoint("lost");
        var executed = 0;
        // Der Befehl kommt an, dann reißt die Verbindung ab (z. B. App beendet): der Server schließt ohne Antwort.
        await using var server = QuittingServer(endpoint, () => Interlocked.Increment(ref executed));
        server.Start();

        var result = await ForwardAsync(endpoint, Request(endpoint, "toggle"), attempts: 5);

        Assert.Equal(1, executed);
        AssertHonest("toggle", result);
    }

    [Fact]
    public async Task A_connection_lost_while_sending_is_reported_and_not_repeated()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Named Pipe: nur Windows");
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var endpoint = Endpoint("sending");
        var connections = 0;
        var listener = Task.Run(async () =>
        {
            while (true)
            {
                await using var pipe = new NamedPipeServerStream(endpoint.PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(limit.Token);
                Interlocked.Increment(ref connections);
            }
        }, limit.Token);

        var result = await ForwardAsync(endpoint, Request(endpoint, "toggle"), attempts: 5);

        AssertHonest("toggle", result);
        Assert.Equal(1, connections);
        await limit.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => listener);
    }

    [Fact]
    public async Task An_answer_that_takes_too_long_is_reported_and_not_repeated()
    {
        var endpoint = Endpoint("slow");
        var executed = 0;
        await using var server = new IpcServer(endpoint, async (_, ct) =>
        {
            Interlocked.Increment(ref executed);
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return new IpcResponse(true, "done");
        });
        server.Start();

        var result = await ForwardAsync(endpoint, Request(endpoint, "stop"), attempts: 5, answerTimeout: TimeSpan.FromSeconds(3));

        Assert.Equal(1, executed);
        AssertHonest("stop", result);
    }

    [Fact]
    public async Task An_answer_over_the_limit_is_reported_and_not_repeated()
    {
        var endpoint = Endpoint("huge");
        var executed = 0;
        var status = Status(new string('a', IpcProtocol.MaxResponseBytes / 4 + 1));
        await using var server = new IpcServer(endpoint, (_, _) =>
        {
            Interlocked.Increment(ref executed);
            return Task.FromResult(new IpcResponse(true, "done", status));
        });
        server.Start();

        var result = await ForwardAsync(endpoint, Request(endpoint, "toggle"), attempts: 3);

        Assert.Equal(1, executed);
        AssertHonest("toggle", result);
    }

    /// <summary>Auf dem UI-Thread: Der Start der App setzt die Sprache, und Fenster anderer Tests hören darauf.</summary>
    [AvaloniaFact]
    public async Task The_status_of_the_app_stays_readable_for_the_longest_selection()
    {
        var data = Path.Combine(Path.GetTempPath(), "wl-once-host-" + Guid.NewGuid().ToString("N"));
        // UiaSelectionSource.MaxChars; „ü“ braucht im JSON sechs Bytes, mehr braucht kein Zeichen.
        var text = new string('ü', 200_000);
        try
        {
            var host = new AppHost(new AppOptions(data), new MemorySecretStore(), _ => new FakeDictationPipeline { RawText = text },
                new FakeRecorder(), new CaptureSink());
            await host.ExecuteAsync("toggle", []);
            var response = await host.ExecuteAsync("toggle", []);
            using var stream = new MemoryStream();
            await IpcProtocol.WriteAsync(stream, response, CancellationToken.None);
            Assert.InRange(stream.Length, 4 * 6 * text.Length, IpcProtocol.MaxResponseBytes / 2);
            stream.Position = 0;

            var read = await IpcProtocol.ReadAsync<IpcResponse>(stream, CancellationToken.None);

            Assert.Equal(text, read?.Status?["lastRaw"]?.GetValue<string>());
        }
        finally
        {
            if (Directory.Exists(data)) // sonst verdeckte das Aufräumen einen früheren Fehler
            {
                Directory.Delete(data, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Reading_stops_at_the_limit_of_the_message_kind()
    {
        using var request = new EndlessStream();
        Assert.Null(await IpcProtocol.ReadAsync<IpcRequest>(request, CancellationToken.None));
        Assert.InRange(request.Delivered, 1, 2 * 64 * 1024);

        using var response = new EndlessStream();
        Assert.Null(await IpcProtocol.ReadAsync<IpcResponse>(response, CancellationToken.None));
        Assert.InRange(response.Delivered, 1, IpcProtocol.MaxResponseBytes + 64 * 1024);
    }

    [Fact]
    public async Task A_request_over_the_limit_is_not_executed()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var endpoint = Endpoint("request");
        var executed = 0;
        await using var server = new IpcServer(endpoint, (_, _) =>
        {
            Interlocked.Increment(ref executed);
            return Task.FromResult(new IpcResponse(true, "done"));
        });
        server.Start();
        await using var stream = await endpoint.TryConnectAsync(TimeSpan.FromSeconds(5), limit.Token);
        Assert.NotNull(stream);

        // Lesen und Schreiben gleichzeitig: der Server hört an der Grenze auf zu lesen und antwortet.
        var answer = IpcProtocol.ReadAsync<IpcResponse>(stream, limit.Token);
        try
        {
            await IpcProtocol.WriteAsync(stream, new IpcRequest("toggle", [new string('a', 70_000)]), limit.Token);
            Assert.False((await answer)?.Ok ?? false);
        }
        catch (IOException)
        {
            // Der Server hat die Verbindung geschlossen, bevor alles geschrieben war: ebenso richtig.
        }

        Assert.Equal(0, executed);
    }

    /// <summary>Startet die gebaute App mit einem Verb, das nie eine eigene Instanz startet (wie <see cref="CliEncodingTest"/>).</summary>
    private static async Task<(int Code, string Stdout, string Stderr)> RunCliAsync(params string[] args)
    {
        var exe = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "WhisperLoom.exe" : "WhisperLoom");
        var psi = File.Exists(exe)
            ? new ProcessStartInfo(exe)
            : new ProcessStartInfo("dotnet") { ArgumentList = { Path.Combine(AppContext.BaseDirectory, "WhisperLoom.dll") } };
        foreach (var a in args)
        {
            psi.ArgumentList.Add(a);
        }
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.StandardOutputEncoding = new UTF8Encoding(false);
        psi.StandardErrorEncoding = new UTF8Encoding(false);
        psi.UseShellExecute = false;
        using var process = Process.Start(psi)!;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var stdout = process.StandardOutput.ReadToEndAsync(limit.Token);
        var stderr = process.StandardError.ReadToEndAsync(limit.Token);
        await process.WaitForExitAsync(limit.Token);
        return (process.ExitCode, await stdout, await stderr);
    }

    /// <summary>Eine Gegenstelle, die ohne Zeilenende immer weiter schickt.</summary>
    private sealed class EndlessStream : Stream
    {
        public long Delivered { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            Array.Fill(buffer, (byte)'a', offset, count);
            Delivered += count;
            return count;
        }

        public override void Flush() => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
