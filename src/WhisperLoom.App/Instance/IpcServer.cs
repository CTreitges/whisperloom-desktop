using System.IO.Pipes;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security;
using System.Security.Principal;
using WhisperLoom.App.Services;

namespace WhisperLoom.App.Instance;

/// <summary>
/// Nimmt Befehle eines zweiten Prozesses an (<see cref="InstanceEndpoint"/>) und reicht sie an den Handler.
/// Läuft im Hintergrund, bis <see cref="DisposeAsync"/>; Fehler einer Verbindung beenden den Server nicht.
/// Windows: Der Name der Pipe ist vorhersagbar, und für jede weitere Instanz gilt die Zugriffsliste dessen, der die
/// erste angelegt hat. Die eigene erste Instanz entsteht deshalb nur, wenn es den Namen noch nicht gibt; danach bleibt
/// immer eine eigene Instanz offen. Hat ein anderer den Namen, bedient der Server nichts, schreibt eine Zeile ins Log
/// und versucht es im Abstand von <see cref="RetryDelay"/> erneut.
/// </summary>
internal sealed class IpcServer : IAsyncDisposable
{
    /// <summary>Pause nach einem Fehlversuch beim Annehmen, damit ein besetzter Name keinen Kern auslastet.</summary>
    internal static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(1);

    /// <summary>
    /// So lange wartet eine Verbindung auf ihre Anfrage. Die CLI schickt sie sofort; wer nichts schickt, hielte sonst die
    /// Verbindung offen, bis die App endet. Für den Befehl selbst gilt keine Grenze, <c>stop</c> wartet auf die Pipeline.
    /// </summary>
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(5);

    private readonly InstanceEndpoint _endpoint;
    private readonly Func<IpcRequest, CancellationToken, Task<IpcResponse>> _handler;
    private readonly AppLog? _log;
    private readonly CancellationTokenSource _cts = new();
    private Socket? _listener;
    /// <summary>Windows: schon angelegte Instanz für die nächste Verbindung; null am Start, beim Beenden und nach einem Fehler beim Anlegen.</summary>
    private NamedPipeServerStream? _nextPipe;
    private Task? _loop;
    private int _acceptFailures;
    /// <summary>Ein Ende für alle Aufrufer: Ein zweites <c>quit</c> wartet auf das erste, statt an dessen Resten zu scheitern.</summary>
    private readonly Lazy<Task> _stop;

    public IpcServer(InstanceEndpoint endpoint, Func<IpcRequest, CancellationToken, Task<IpcResponse>> handler, AppLog? log = null)
    {
        _endpoint = endpoint;
        _handler = handler;
        _log = log;
        _stop = new Lazy<Task>(StopAsync);
    }

    /// <summary>Fehlversuche beim Annehmen seit dem Start; bei besetztem Namen höchstens einer je <see cref="RetryDelay"/>.</summary>
    internal int AcceptFailures => Volatile.Read(ref _acceptFailures);

    public void Start()
    {
        if (!OperatingSystem.IsWindows())
        {
            // Wer den Lock hält, darf einen verwaisten Socket eines abgestürzten Vorgängers entfernen.
            File.Delete(_endpoint.SocketPath);
            _listener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            _listener.Bind(new UnixDomainSocketEndPoint(_endpoint.SocketPath));
            File.SetUnixFileMode(_endpoint.SocketPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            _listener.Listen(8);
        }
        _loop = Task.Run(() => LoopAsync(_cts.Token));
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        var failing = false;
        while (!ct.IsCancellationRequested)
        {
            Stream stream;
            try
            {
                stream = await AcceptAsync(ct).ConfigureAwait(false);
                failing = false;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception e) when (e is IOException or SocketException or UnauthorizedAccessException)
            {
                // UnauthorizedAccessException: der Name der Pipe ist in fremder Hand (siehe AcceptAsync).
                Interlocked.Increment(ref _acceptFailures);
                if (!failing)
                {
                    // Eine Zeile je Ausfall, nicht je Versuch.
                    failing = true;
                    _log?.Event("ipc.listen.failed", ("error", e.GetType().Name));
                }
                // Doku: learn.microsoft.com/dotnet/api/system.threading.tasks.configureawaitoptions — SuppressThrowing:
                // ein Abbruch endet ohne Ausnahme (abgerufen 2026-12-16); die Schleifenbedingung beendet dann den Server.
                await Task.Delay(RetryDelay, ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                continue;
            }
            // Bewusst ohne ct an Task.Run: ein Abbruch vor dem Start verwirft die Arbeit („cancel the work if it has not
            // yet started“), dann schlösse niemand die angenommene Verbindung. ServeAsync bricht selbst ab und schließt sie.
            // Doku: learn.microsoft.com/dotnet/api/system.threading.tasks.task.run (abgerufen 2026-12-24).
            _ = Task.Run(() => ServeAsync(stream, ct));
        }
    }

    private async Task<Stream> AcceptAsync(CancellationToken ct)
    {
        if (_listener is not null)
        {
            var client = await _listener.AcceptAsync(ct).ConfigureAwait(false);
            return new NetworkStream(client, ownsSocket: true);
        }
        // Ohne vorbereitete Instanz steht nicht fest, dass der Name noch in eigener Hand ist: dann nur als erste Instanz.
        var pipe = _nextPipe ?? CreatePipe(first: true);
        _nextPipe = null;
        try
        {
            try
            {
                await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
            }
            finally
            {
                // Ob verbunden oder verbraucht (der Client war schon wieder weg): die nächste Instanz entsteht, solange
                // diese noch offen ist. So bleibt der Name lückenlos in eigener Hand. Beim Beenden braucht es keine mehr.
                if (!ct.IsCancellationRequested)
                {
                    _nextPipe = CreatePipe(first: false);
                }
            }
            return pipe;
        }
        catch
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    // Doku: learn.microsoft.com/dotnet/api/system.io.pipes.namedpipeserverstream (abgerufen 2026-10-30);
    // learn.microsoft.com/dotnet/api/system.io.pipes.pipeoptions — FirstPipeInstance = 0x80000, das ist
    // FILE_FLAG_FIRST_PIPE_INSTANCE aus learn.microsoft.com/windows/win32/api/winbase/nf-winbase-createnamedpipea:
    // gibt es schon eine Instanz, scheitert das Anlegen mit ERROR_ACCESS_DENIED; für eine weitere Instanz braucht man
    // FILE_CREATE_PIPE_INSTANCE an der Pipe, und die Zugriffsliste des Aufrufs gilt nur für eine neue Pipe
    // (beide abgerufen 2026-12-16). CurrentUserOnly setzt diese Liste auf das eigene Konto.
    private NamedPipeServerStream CreatePipe(bool first) => new(
        _endpoint.PipeName,
        PipeDirection.InOut,
        NamedPipeServerStream.MaxAllowedServerInstances,
        PipeTransmissionMode.Byte,
        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | (first ? PipeOptions.FirstPipeInstance : PipeOptions.None));

    private async Task ServeAsync(Stream stream, CancellationToken ct)
    {
        await using (stream.ConfigureAwait(false))
        {
            try
            {
                var request = await ReadRequestAsync(stream, ct).ConfigureAwait(false);
                if (request is not null && OperatingSystem.IsWindows() && stream is NamedPipeServerStream pipe && !IsOwnUser(pipe))
                {
                    // Kein Befehl und keine Antwort für einen Aufrufer, dessen Konto nicht feststeht.
                    _log?.Event("ipc.caller.rejected");
                    return;
                }
                var response = request is null
                    ? new IpcResponse(false, "Ungültige Anfrage.")
                    : await HandleAsync(request, ct).ConfigureAwait(false);
                await IpcProtocol.WriteAsync(stream, response, ct).ConfigureAwait(false);
            }
            catch (Exception e) when (e is IOException or SocketException or OperationCanceledException)
            {
                // Client weg oder Server endet: nichts zu tun.
            }
        }
    }

    private static async Task<IpcRequest?> ReadRequestAsync(Stream stream, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(RequestTimeout);
        return await IpcProtocol.ReadAsync<IpcRequest>(stream, limit.Token).ConfigureAwait(false);
    }

    /// <summary>
    /// Führt den Befehl aus. Scheitert er unerwartet, bekommt der Client trotzdem eine Antwort; sie und das Log nennen nur die
    /// Fehlerklasse, denn die Meldung kann Diktattext enthalten. Endet der Server, endet auch das Warten: Der Handler der App
    /// beachtet <paramref name="ct"/> nicht, die Verbindung bliebe sonst offen, bis er fertig ist.
    /// </summary>
    // Doku: learn.microsoft.com/dotnet/api/system.threading.tasks.task-1.waitasync (abgerufen 2026-12-24)
    private async Task<IpcResponse> HandleAsync(IpcRequest request, CancellationToken ct)
    {
        try
        {
            return await _handler(request, ct).WaitAsync(ct).ConfigureAwait(false);
        }
        catch (Exception e) when (!ct.IsCancellationRequested && e is not (IOException or SocketException))
        {
            _log?.Event("ipc.command.failed", ("error", e.GetType().Name));
            return new IpcResponse(false, $"Der Befehl ist unerwartet gescheitert ({e.GetType().Name}).");
        }
    }

    /// <summary>
    /// Gehört der Client zum eigenen Konto? Die Zugriffsliste der Pipe lässt schon nur das eigene Konto zu; die Prüfung
    /// am Aufrufer selbst greift, falls diese Liste einmal nicht die eigene ist. Erst nach dem Lesen der Anfrage
    /// aufrufen: Windows nimmt das Konto aus der zuletzt gelesenen Nachricht. Jeder Zweifel (der Client weist sich
    /// nicht aus, Fehler beim Abfragen) zählt als fremd.
    /// </summary>
    // Doku: learn.microsoft.com/dotnet/api/system.io.pipes.namedpipeserverstream.runasclient — „Once the client has
    // written to the pipe its security token will be available“; learn.microsoft.com/windows/win32/api/namedpipeapi/
    // nf-namedpipeapi-impersonatenamedpipeclient — „the security context of the last message read from the pipe“
    // (beide abgerufen 2026-12-16).
    [SupportedOSPlatform("windows")]
    private static bool IsOwnUser(NamedPipeServerStream pipe)
    {
        try
        {
            SecurityIdentifier? caller = null;
            pipe.RunAsClient(() =>
            {
                // ifImpersonating: ohne Token des Clients gibt es null, nie ersatzweise das eigene Prozess-Token.
                using var identity = WindowsIdentity.GetCurrent(ifImpersonating: true);
                caller = identity?.User;
            });
            using var own = WindowsIdentity.GetCurrent();
            return caller is not null && caller == own.User;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>Beendet den Server und räumt auf. Wirft nicht: Danach beendet die App noch die Begleitprozesse und sich selbst.</summary>
    public ValueTask DisposeAsync() => new(_stop.Value);

    private async Task StopAsync()
    {
        // Erst das Ende der Schleife abwarten, dann den Socket schließen: sonst trifft ein Annehmen, das gerade beginnt, auf
        // einen geschlossenen Socket (ObjectDisposedException). Hängen kann das nicht: die Schleife wartet nur auf das
        // Annehmen und die Pause, und beide enden mit dem Abbruch; eine laufende Verbindung wartet sie nie ab.
        // Doku: learn.microsoft.com/dotnet/api/system.net.sockets.socket.acceptasync — cancellationToken bricht das Warten
        // mit OperationCanceledException ab (abgerufen 2026-12-24).
        await _cts.CancelAsync().ConfigureAwait(false);
        try
        {
            if (_loop is not null)
            {
                await _loop.ConfigureAwait(false);
            }
        }
        catch (Exception e)
        {
            LogStopFailure(e); // Die Schleife war schon vorher gescheitert; aufgeräumt wird trotzdem.
        }
        if (_nextPipe is not null)
        {
            await _nextPipe.DisposeAsync().ConfigureAwait(false);
        }
        _cts.Dispose();
        if (_listener is not null)
        {
            _listener.Dispose();
            try
            {
                File.Delete(_endpoint.SocketPath);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                LogStopFailure(e); // Der nächste Start löscht eine verwaiste Socket-Datei selbst.
            }
        }
    }

    private void LogStopFailure(Exception error)
    {
        try
        {
            _log?.Event("ipc.stop.failed", ("error", error.GetType().Name));
        }
        catch (Exception)
        {
            // Das Log selbst kann der Grund sein, warum die Schleife gescheitert ist.
        }
    }
}
