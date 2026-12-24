using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Instance;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Services;

namespace WhisperLoom.App.Tests.Instance;

/// <summary>
/// Sicherheits-Audit F5: Der Befehlskanal unter Windows ist eine Named Pipe mit vorhersagbarem Namen. Legt jemand
/// anderes die erste Instanz an, gilt dessen Zugriffsliste für jede weitere — die App darf auf so einer Pipe nichts
/// bedienen, muss den Ausfall überleben und den Namen übernehmen, sobald er frei ist. Ein zweites Konto gibt es im
/// Test nicht: die „fremde“ erste Instanz legt der Test selbst an, mit der Zugriffsliste, die ein anderes Konto setzen
/// könnte. Pipe, Protokoll, Server und Client sind echt.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class IpcPipeOwnershipTest
{
    private static InstanceEndpoint Endpoint(string name) =>
        new(Path.Combine(Path.GetTempPath(), $"wl-pipe-{name}-" + Guid.NewGuid().ToString("N")));

    private static void WindowsOnly() => Assert.SkipUnless(OperatingSystem.IsWindows(), "Named Pipe: nur Windows");

    /// <summary>„Jemand war schneller“: die erste Instanz entsteht außerhalb der App.</summary>
    /// <param name="mine">Rechte des eigenen Kontos an der fremden Pipe.</param>
    /// <param name="world">Rechte für „Jeder“; 0 = kein Eintrag.</param>
    private static NamedPipeServerStream ForeignFirstInstance(InstanceEndpoint endpoint, PipeAccessRights mine,
        PipeAccessRights world = 0, int maxInstances = NamedPipeServerStream.MaxAllowedServerInstances)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var security = new PipeSecurity();
        security.AddAccessRule(new PipeAccessRule(identity.User!, mine, AccessControlType.Allow));
        if (world != 0)
        {
            security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.WorldSid, null), world,
                AccessControlType.Allow));
        }
        return NamedPipeServerStreamAcl.Create(endpoint.PipeName, PipeDirection.InOut, maxInstances,
            PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, security);
    }

    /// <summary>Wartet, bis <paramref name="condition"/> gilt; false nach zehn Sekunden.</summary>
    private static async Task<bool> Eventually(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(10))
            {
                return false;
            }
            await Task.Delay(20);
        }
        return true;
    }

    [Fact]
    public async Task Keeps_the_name_while_serving_several_clients()
    {
        WindowsOnly();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var endpoint = Endpoint("handover");
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var server = new IpcServer(endpoint, async (request, _) =>
        {
            if (request.Verb == "hold")
            {
                await release.Task;
            }
            return new IpcResponse(true, request.Verb);
        });
        server.Start();

        // Eine Verbindung bleibt offen (wie ein langes „stop“), zwei weitere kommen währenddessen nacheinander dran.
        await using var held = await endpoint.TryConnectAsync(TimeSpan.FromSeconds(5), limit.Token);
        Assert.NotNull(held);
        await IpcProtocol.WriteAsync(held, new IpcRequest("hold", []), limit.Token);
        foreach (var verb in new[] { "a", "b" })
        {
            await using var stream = await endpoint.TryConnectAsync(TimeSpan.FromSeconds(5), limit.Token);
            Assert.NotNull(stream);
            await IpcProtocol.WriteAsync(stream, new IpcRequest(verb, []), limit.Token);
            Assert.Equal(verb, (await IpcProtocol.ReadAsync<IpcResponse>(stream, limit.Token))?.Message);
        }
        // Solange der Server läuft, kann niemand eine „erste Instanz“ unter dem Namen anlegen.
        Assert.Throws<UnauthorizedAccessException>(() => new NamedPipeServerStream(endpoint.PipeName, PipeDirection.InOut,
            NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, PipeOptions.FirstPipeInstance));

        release.SetResult();
        Assert.Equal("hold", (await IpcProtocol.ReadAsync<IpcResponse>(held, limit.Token))?.Message);
        Assert.Equal(0, server.AcceptFailures);
    }

    [Fact]
    public async Task Does_not_serve_a_pipe_whose_first_instance_someone_else_created()
    {
        WindowsOnly();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var endpoint = Endpoint("foreign");
        await using var foreign = ForeignFirstInstance(endpoint, PipeAccessRights.FullControl, world: PipeAccessRights.ReadWrite);
        // Die fremde Instanz belegen: der nächste Client könnte nur noch bei der App landen.
        var waiting = foreign.WaitForConnectionAsync(limit.Token);
        await using var blocker = new NamedPipeClientStream(".", endpoint.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await blocker.ConnectAsync(2000, limit.Token);
        await waiting;

        var served = 0;
        await using var server = new IpcServer(endpoint, (_, _) =>
        {
            Interlocked.Increment(ref served);
            return Task.FromResult(new IpcResponse(true, "app"));
        });
        server.Start();
        // Die App bemerkt den fremden Namen, statt sich als weitere Instanz anzuhängen.
        Assert.True(await Eventually(() => server.AcceptFailures >= 1), "Der Server hat die fremde Pipe nicht bemerkt.");
        // Ein Client ohne Besitzer-Prüfung, wie ihn ein anderes Konto schreiben würde.
        await using var client = new NamedPipeClientStream(".", endpoint.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            await client.ConnectAsync(1500, limit.Token);
            await IpcProtocol.WriteAsync(client, new IpcRequest("status", []), limit.Token);
            await IpcProtocol.ReadAsync<IpcResponse>(client, limit.Token);
        }
        catch (Exception e) when (e is TimeoutException or IOException)
        {
            // Keine Instanz der App unter dem Namen: genau das ist richtig.
        }

        Assert.Equal(0, served);
    }

    [Fact]
    public async Task Takes_the_name_once_the_foreign_pipe_is_gone()
    {
        WindowsOnly();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var endpoint = Endpoint("deny");
        // Lesen und Schreiben, aber kein Anlegen weiterer Instanzen: für ein fremdes Konto ist das der Windows-Standard.
        var foreign = ForeignFirstInstance(endpoint, PipeAccessRights.ReadWrite);
        await using var server = new IpcServer(endpoint, (_, _) => Task.FromResult(new IpcResponse(true, "app")));
        try
        {
            server.Start();
            // Erst wenn der Server am fremden Namen gescheitert ist, gibt der Test ihn frei.
            Assert.True(await Eventually(() => server.AcceptFailures >= 1), "Der Server hat die fremde Pipe nicht bemerkt.");
        }
        finally
        {
            await foreign.DisposeAsync();
        }

        await using var stream = await endpoint.TryConnectAsync(TimeSpan.FromSeconds(5), limit.Token);
        Assert.NotNull(stream);
        await IpcProtocol.WriteAsync(stream, new IpcRequest("status", []), limit.Token);
        var answer = await IpcProtocol.ReadAsync<IpcResponse>(stream, limit.Token);
        Assert.Equal("app", answer?.Message);
    }

    [Fact]
    public async Task Waits_between_failed_attempts_and_logs_the_outage_once()
    {
        WindowsOnly();
        var endpoint = Endpoint("busy");
        // Obergrenze 1: jedes weitere Anlegen scheitert, solange die fremde Instanz steht.
        await using var foreign = ForeignFirstInstance(endpoint, PipeAccessRights.FullControl, maxInstances: 1);
        var log = new AppLog(endpoint.DataDir);
        try
        {
            await using (var server = new IpcServer(endpoint, (_, _) => Task.FromResult(new IpcResponse(true, "app")), log))
            {
                server.Start();
                // Nach dem ersten Fehlversuch geht es weiter …
                Assert.True(await Eventually(() => server.AcceptFailures >= 2), "Der Server hat es kein zweites Mal versucht.");
                await Task.Delay(IpcServer.RetryDelay * 1.5);
                // … aber nur im Takt der Pause: ohne sie wären es in dieser Zeit Zehntausende (ein Kern voll).
                Assert.InRange(server.AcceptFailures, 2, 6);
            }
            var lines = File.ReadAllLines(log.FilePath).Where(l => l.Contains(" ipc.listen.failed ")).ToArray();
            // Eine Zeile je Ausfall, nicht je Versuch, und nur die Fehlerklasse. An der Obergrenze meldet Windows
            // „alle Instanzen belegt“ (IOException) statt „Zugriff verweigert“.
            Assert.Single(lines);
            Assert.EndsWith(" ipc.listen.failed error=IOException", lines[0]);
        }
        finally
        {
            Directory.Delete(endpoint.DataDir, recursive: true);
        }
    }

    [Theory]
    // Der Client verbirgt sein Konto: die App kann nicht prüfen, wer fragt, und führt nichts aus.
    [InlineData(TokenImpersonationLevel.Anonymous, 0)]
    // Gegenprobe: das eigene Konto wird schon auf der Stufe „nur ausweisen“ erkannt.
    [InlineData(TokenImpersonationLevel.Identification, 1)]
    public async Task Runs_a_command_only_for_a_caller_it_can_identify_as_the_own_user(TokenImpersonationLevel level, int expected)
    {
        WindowsOnly();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var endpoint = Endpoint("caller");
        var served = 0;
        await using var server = new IpcServer(endpoint, (_, _) =>
        {
            Interlocked.Increment(ref served);
            return Task.FromResult(new IpcResponse(true, "app"));
        });
        server.Start();

        await using var client = new NamedPipeClientStream(".", endpoint.PipeName, PipeDirection.InOut,
            PipeOptions.Asynchronous, level);
        await client.ConnectAsync(5000, limit.Token);
        try
        {
            await IpcProtocol.WriteAsync(client, new IpcRequest("start", []), limit.Token);
            await IpcProtocol.ReadAsync<IpcResponse>(client, limit.Token);
        }
        catch (IOException)
        {
            // Die App hat die Verbindung ohne Antwort geschlossen.
        }

        Assert.Equal(expected, served);
    }

    [Fact]
    public async Task TryConnect_returns_null_when_the_pipe_denies_access()
    {
        WindowsOnly();
        var endpoint = Endpoint("client");
        // Eine fremde Pipe, an der das eigene Konto weder lesen noch schreiben darf.
        await using var foreign = ForeignFirstInstance(endpoint, PipeAccessRights.ReadPermissions);

        await using var stream = await endpoint.TryConnectAsync(TimeSpan.FromMilliseconds(500), CancellationToken.None);

        Assert.Null(stream);
    }

    /// <summary>
    /// Läuft die App als Administrator, kommt das <c>reload</c> nach <c>import</c>, <c>provision</c> oder <c>join</c> nicht an. Der Befehl
    /// endete trotzdem ohne ein Wort, und die App überschrieb die Änderung beim nächsten Speichern.
    /// </summary>
    [Theory]
    [InlineData("import", "Fix_ReloadUnreachable")]
    [InlineData("provision", "Fix_ReloadUnreachable")]
    [InlineData("join", "Fix_ReloadUnreachableJoin")] // ein zweites join endet mit „schon verbunden“ oder legt ein zweites Gerät an
    public async Task A_running_app_that_refuses_the_reload_is_reported(string verb, string text)
    {
        WindowsOnly();
        var endpoint = Endpoint("reload");
        await using var foreign = ForeignFirstInstance(endpoint, PipeAccessRights.ReadPermissions);

        var (output, error) = await ReloadAsync(endpoint, verb);

        Assert.Equal("", output);
        Assert.Contains(error, new[] { "de", "en" }.Select(l => "warn " + Loc.LoadTable(l)[text])); // Sprache des Systems
    }

    [Fact]
    public async Task Without_a_running_app_or_with_one_that_reloads_there_is_no_warning()
    {
        WindowsOnly();
        var endpoint = Endpoint("quiet");
        Assert.Equal(("", ""), await ReloadAsync(endpoint, "import"));

        await using var server = new IpcServer(endpoint, (request, _) => Task.FromResult(new IpcResponse(true, request.Verb + "ed")));
        server.Start();
        Assert.Equal(("reloaded", ""), await ReloadAsync(endpoint, "import"));
    }

    private static Task<(string Output, string Error)> ReloadAsync(InstanceEndpoint endpoint, string verb) => Task.Run(() =>
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        Program.ReloadRunning(endpoint, new CliRequest(verb, ["datei.json"], new AppOptions(endpoint.DataDir), Json: false), output, error);
        return (output.ToString().Trim(), error.ToString().Trim());
    });
}
