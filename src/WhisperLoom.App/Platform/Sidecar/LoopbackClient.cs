namespace WhisperLoom.App.Platform.Sidecar;

/// <summary>
/// HTTP-Client für Begleitprozesse auf 127.0.0.1: ohne Proxy, ohne eigenes Zeitlimit und mit einer neuen Verbindung je
/// Anfrage. Die Besitz-Prüfung (<see cref="PortOwner"/>) sieht nur, wer auf dem Port lauscht. Nimmt ein fremdes Programm vor
/// dem Kind eine Health-Verbindung an und schließt dann nur seinen Listener, gehört der Port dem Kind, die offene Verbindung
/// aber weiter dem fremden Programm; aus dem Verbindungs-Pool gingen Audio, Diktattext und Token dorthin (Audit F8).
/// </summary>
// Doku: learn.microsoft.com/dotnet/fundamentals/networking/http/httpclient-guidelines, „Pooled connections“: Nach Ablauf von
// PooledConnectionLifetime wird die Verbindung nach ihrer Anfrage geschlossen (abgerufen 2026-12-24); 0 = nie wiederverwenden.
internal static class LoopbackClient
{
    public static HttpClient Create() =>
        new(new SocketsHttpHandler { UseProxy = false, PooledConnectionLifetime = TimeSpan.Zero }) { Timeout = Timeout.InfiniteTimeSpan };
}
