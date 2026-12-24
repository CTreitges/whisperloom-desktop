using System.Net;
using System.Net.Sockets;
using System.Text;
using WhisperLoom.App.Platform.Sidecar;
using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Pipeline;

namespace WhisperLoom.App.Tests.Security;

/// <summary>
/// Sicherheits-Audit F8, Review-Fund: Eine Health-Verbindung, die ein fremdes Programm vor dem Kind angenommen hat, darf keine
/// spätere Anfrage tragen. Der Server hier hält jede Verbindung offen und bietet sie zur Wiederverwendung an (HTTP/1.1
/// keep-alive); die Clients beider Begleitprozesse müssen trotzdem je Anfrage neu verbinden.
/// </summary>
public sealed class LoopbackClientTest : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("wl-loopback-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public async Task Spracherkennung_verbindet_je_Anfrage_neu()
    {
        await using var stt = new LocalStt(_dir, () => new WhisperLoomSettings());

        Assert.Equal(["1", "2", "3"], await ConnectionPerRequestAsync(stt.LoopbackHttp));
    }

    [Fact]
    public async Task Textmodell_verbindet_je_Anfrage_neu()
    {
        await using var engine = new BundledTextEngine(_dir, () => new WhisperLoomSettings(), CoreText.Prompts, new TextCleanup([]));

        Assert.Equal(["1", "2", "3"], await ConnectionPerRequestAsync(engine.LoopbackHttp));
    }

    /// <summary>Gegenprobe zum Test-Server: ein Client mit Verbindungs-Pool bleibt bei der ersten Verbindung.</summary>
    [Fact]
    public async Task Gegenprobe_mit_Verbindungs_Pool_bleibt_es_bei_der_ersten_Verbindung()
    {
        using var pooled = new HttpClient(new SocketsHttpHandler { UseProxy = false });

        Assert.Equal(["1", "1", "1"], await ConnectionPerRequestAsync(pooled));
    }

    /// <summary>Drei Anfragen nacheinander; die Antwort nennt jeweils die Nummer der Verbindung, auf der sie ankam.</summary>
    private static async Task<List<string>> ConnectionPerRequestAsync(HttpClient http)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var url = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/health";
        var server = ServeAsync(listener, limit.Token);

        var answers = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            answers.Add(await http.GetStringAsync(url, limit.Token));
        }

        await limit.CancelAsync();
        await Record.ExceptionAsync(() => server);
        return answers;
    }

    private static async Task ServeAsync(TcpListener listener, CancellationToken ct)
    {
        for (var number = 1; ; number++)
        {
            var client = await listener.AcceptTcpClientAsync(ct);
            _ = AnswerAsync(client, number, ct);
        }
    }

    /// <summary>Beantwortet alle Anfragen einer Verbindung und schließt sie nie von sich aus.</summary>
    private static async Task AnswerAsync(TcpClient client, int number, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                var buffer = new byte[4096];
                var response = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: 1\r\n\r\n{number}");
                // Eine GET-Anfrage ohne Körper kommt auf dem Loopback in einem Stück an.
                while (await stream.ReadAsync(buffer, ct) > 0)
                {
                    await stream.WriteAsync(response, ct);
                }
            }
            catch (Exception e) when (e is IOException or OperationCanceledException)
            {
                // Der Client hat die Verbindung geschlossen oder der Test ist zu Ende.
            }
        }
    }
}
