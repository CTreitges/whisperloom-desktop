using System.IO.Pipes;
using WhisperLoom.App.Instance;
using WhisperLoom.App.Services;

namespace WhisperLoom.App.Tests.Instance;

/// <summary>
/// Nr. 108, Restfälle des <see cref="IpcServer"/>: ein Befehl, der unerwartet scheitert oder beim Beenden noch läuft, ein Client,
/// der nichts schickt, und ein Ende nach einem Fehler. Server, Protokoll und Verbindung sind echt.
/// </summary>
public sealed class IpcServerFailureTest
{
    /// <summary>Weit über dem, was hier dauern darf: wer es erreicht, hängt.</summary>
    private static readonly TimeSpan Hang = TimeSpan.FromSeconds(15);

    private static InstanceEndpoint Endpoint(string name) =>
        new(Path.Combine(Path.GetTempPath(), $"wl-fail-{name}-" + Guid.NewGuid().ToString("N")));

    private static async Task<Stream> ConnectAsync(InstanceEndpoint endpoint)
    {
        var stream = await endpoint.TryConnectAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
        Assert.NotNull(stream);
        return stream;
    }

    /// <summary>Schließt der Server die Verbindung innerhalb der Frist?</summary>
    private static async Task<bool> IsClosedAsync(Stream client)
    {
        using var limit = new CancellationTokenSource(Hang);
        try
        {
            return await client.ReadAsync(new byte[1], limit.Token) == 0;
        }
        catch (IOException)
        {
            return true; // Verbindung getrennt: ebenfalls geschlossen.
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>Auch bei Fehlern, die sonst eine abgerissene Verbindung bedeuten, z. B. <c>sync</c> bei voller Platte.</summary>
    [Theory]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(OperationCanceledException))]
    [InlineData(typeof(IOException))]
    [InlineData(typeof(System.Net.Sockets.SocketException))]
    public async Task Ein_unerwartet_gescheiterter_Befehl_bekommt_eine_Antwort_ohne_Inhalte(Type kind)
    {
        var data = Path.Combine(Path.GetTempPath(), "wl-fail-log-" + Guid.NewGuid().ToString("N"));
        try
        {
            var endpoint = Endpoint("handler");
            var log = new AppLog(data);
            var error = kind == typeof(System.Net.Sockets.SocketException) ? new System.Net.Sockets.SocketException(10054, "Diktattext")
                : (Exception)Activator.CreateInstance(kind, "Diktattext")!;
            await using var server = new IpcServer(endpoint, (_, _) => throw error, log);
            server.Start();
            await using var client = await ConnectAsync(endpoint);
            using var limit = new CancellationTokenSource(Hang);

            await IpcProtocol.WriteAsync(client, new IpcRequest("toggle", []), limit.Token);
            var answer = await IpcProtocol.ReadAsync<IpcResponse>(client, limit.Token);

            Assert.NotNull(answer); // ohne Fix: Verbindung ohne Antwort geschlossen
            Assert.False(answer.Ok);
            Assert.Contains(error.GetType().Name, answer.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("Diktattext", answer.Message, StringComparison.Ordinal);
            var lines = await File.ReadAllTextAsync(log.FilePath, limit.Token);
            Assert.Contains($" ipc.command.failed error={error.GetType().Name}", lines, StringComparison.Ordinal);
            Assert.DoesNotContain("Diktattext", lines, StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(data)) // sonst verdeckte das Aufräumen einen früheren Fehler
            {
                Directory.Delete(data, recursive: true);
            }
        }
    }

    /// <summary>Die Grenze gilt nur bis zur Anfrage: Ein Befehl, der länger braucht als sie, bekommt weiter seine Antwort.</summary>
    [Fact]
    public async Task Wer_nichts_schickt_wird_getrennt_ein_langer_Befehl_nicht()
    {
        var endpoint = Endpoint("silent");
        await using var server = new IpcServer(endpoint, async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(7), ct);
            return new IpcResponse(true, "done");
        });
        server.Start();
        await using var silent = await ConnectAsync(endpoint);
        await using var busy = await ConnectAsync(endpoint);
        using var limit = new CancellationTokenSource(Hang);

        var closed = IsClosedAsync(silent);
        await IpcProtocol.WriteAsync(busy, new IpcRequest("stop", []), limit.Token);

        Assert.Equal("done", (await IpcProtocol.ReadAsync<IpcResponse>(busy, limit.Token))?.Message);
        Assert.True(await closed, "Die stumme Verbindung blieb offen.");
    }

    /// <summary>Wie in der App: Der Handler beachtet das Token nicht und ist beim Beenden noch nicht fertig.</summary>
    [Fact]
    public async Task Beenden_schliesst_die_Verbindung_eines_laufenden_Befehls()
    {
        var endpoint = Endpoint("busy");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var never = new TaskCompletionSource<IpcResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        var server = new IpcServer(endpoint, (_, _) =>
        {
            entered.SetResult();
            return never.Task;
        });
        server.Start();
        await using var client = await ConnectAsync(endpoint);
        await IpcProtocol.WriteAsync(client, new IpcRequest("stop", []), CancellationToken.None);
        await entered.Task.WaitAsync(Hang);

        await server.DisposeAsync().AsTask().WaitAsync(Hang);

        Assert.True(await IsClosedAsync(client), "Die Verbindung blieb offen.");
    }

    [Fact]
    public async Task Zweimal_beenden_ist_erlaubt()
    {
        var server = new IpcServer(Endpoint("twice"), (_, _) => Task.FromResult(new IpcResponse(true, "app")));
        server.Start();

        await Task.WhenAll(server.DisposeAsync().AsTask(), server.DisposeAsync().AsTask()).WaitAsync(Hang);
        await server.DisposeAsync().AsTask().WaitAsync(Hang);
    }

    /// <summary>
    /// Die Annahmeschleife ist schon gescheitert (hier am Log: Der Pfad ist ungültig, und der Name der Pipe gehört jemand anderem).
    /// Das Ende wirft trotzdem nicht, sonst blieben nach „Beenden“ die Begleitprozesse und die App selbst stehen.
    /// </summary>
    [Fact]
    public async Task Beenden_gelingt_auch_nach_einer_gescheiterten_Schleife()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Named Pipe: nur Windows");
        var endpoint = Endpoint("loop");
        await using var foreign = new NamedPipeServerStream(endpoint.PipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        var server = new IpcServer(endpoint, (_, _) => Task.FromResult(new IpcResponse(true, "app")), new AppLog("un\0gültig"));
        server.Start();
        using var limit = new CancellationTokenSource(Hang);
        while (server.AcceptFailures == 0)
        {
            await Task.Delay(10, limit.Token);
        }

        await server.DisposeAsync().AsTask().WaitAsync(Hang);
    }

    [Fact]
    public async Task Beenden_gelingt_auch_wenn_sich_der_Socket_nicht_loeschen_laesst()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix-Socket: nur Linux");
        var endpoint = Endpoint("socket");
        var server = new IpcServer(endpoint, (_, _) => Task.FromResult(new IpcResponse(true, "app")));
        server.Start();
        File.Delete(endpoint.SocketPath);
        Directory.CreateDirectory(endpoint.SocketPath);
        try
        {
            await server.DisposeAsync().AsTask().WaitAsync(Hang);
        }
        finally
        {
            Directory.Delete(endpoint.SocketPath);
        }
    }
}
