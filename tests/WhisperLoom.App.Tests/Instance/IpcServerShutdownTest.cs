using WhisperLoom.App.Instance;

namespace WhisperLoom.App.Tests.Instance;

/// <summary>
/// Beenden des <see cref="IpcServer"/>, während Verbindungen ankommen. Die Fehler hier sind Wettläufe zwischen Abbruch
/// und Annahmeschleife und treten je nach Rechner und Last nicht in jeder Runde auf; deshalb viele kurze Runden.
/// Server, Protokoll und Verbindung sind echt.
/// </summary>
public sealed class IpcServerShutdownTest
{
    /// <summary>Weit über der Dauer einer Runde (Millisekunden): wer sie erreicht, hängt.</summary>
    private static readonly TimeSpan Hang = TimeSpan.FromSeconds(5);

    private static InstanceEndpoint Endpoint(string name) =>
        new(Path.Combine(Path.GetTempPath(), $"wl-stop-{name}-" + Guid.NewGuid().ToString("N")));

    [Fact]
    public async Task Closes_a_connection_that_arrives_while_stopping()
    {
        const int Rounds = 1000;
        for (var round = 0; round < Rounds; round++)
        {
            var endpoint = Endpoint("client");
            Stream? connected;
            await using (var server = new IpcServer(endpoint, (_, _) => Task.FromResult(new IpcResponse(true, "app"))))
            {
                server.Start();
                connected = await endpoint.TryConnectAsync(Hang, CancellationToken.None);
            }
            Assert.NotNull(connected);
            await using var client = connected;

            // Der Client hat nichts gesendet und wartet: das Ende des Servers muss ihn freigeben.
            using var limit = new CancellationTokenSource(Hang);
            try
            {
                Assert.Equal(0, await client.ReadAsync(new byte[1], limit.Token));
            }
            catch (IOException)
            {
                // Verbindung getrennt: ebenfalls geschlossen.
            }
            catch (OperationCanceledException)
            {
                Assert.Fail($"Runde {round}: Der beendete Server hat die Verbindung offen gelassen.");
            }
        }
    }

    [Fact]
    public async Task Stops_cleanly_while_the_accept_loop_is_starting()
    {
        // Unter Windows gibt es den lauschenden Socket nicht, um dessen Schließen es hier geht.
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix-Socket: nur Linux");
        const int Rounds = 3000;
        for (var round = 0; round < Rounds; round++)
        {
            var endpoint = Endpoint("socket");
            var server = new IpcServer(endpoint, (_, _) => Task.FromResult(new IpcResponse(true, "app")));
            server.Start();

            // Ohne die richtige Reihenfolge wirft das hier manchmal ObjectDisposedException; TimeoutException = hängt.
            await server.DisposeAsync().AsTask().WaitAsync(Hang);

            Assert.False(File.Exists(endpoint.SocketPath), $"Runde {round}: Die Socket-Datei ist noch da.");
        }
    }
}
