using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using WhisperLoom.App.Services;
using WhisperLoom.Core.Contracts;

namespace WhisperLoom.App.Secrets;

/// <summary>
/// Sperre der gespeicherten Keys, nachdem eine unlesbare settings.json auf die Standardwerte gefallen ist: Für welches Ziel sie
/// eingegeben wurden, weiß die App dann nicht mehr. Ein Key gilt erst wieder, wenn ihn der Nutzer neu eingibt; er bestätigt damit
/// das jetzige Ziel. Steht in <c>&lt;Datenordner&gt;/key-lock.json</c>, nur mit Namen, nie mit Werten, und überlebt so Speichern und
/// Neustart. Wird bei jedem Zugriff frisch gelesen: CLI (<c>key set</c>, <c>provision</c>) und laufende App teilen die Datei.
/// </summary>
internal sealed class KeyLock(string dataDir)
{
    private readonly Lock _gate = new();
    private State? _memory;

    public string FilePath { get; } = Path.Combine(dataDir, "key-lock.json");

    /// <param name="Source">Prüfsumme der unlesbaren Datei, solange sie noch die letzte ist; danach leer (<see cref="Settle"/>).</param>
    /// <param name="Lifted">Namen der seitdem neu eingegebenen Keys; alle anderen sind gesperrt. Aufzählen ließen sie sich nicht,
    /// denn die Namen eigener Anbieter standen in der unlesbaren Datei.</param>
    private sealed record State(string Source, IReadOnlySet<string> Lifted);

    /// <summary>Darf <paramref name="name"/> nicht hinaus? Im Zweifel ja.</summary>
    public bool Holds(string name)
    {
        lock (_gate)
        {
            return Read() is { } state && !state.Lifted.Contains(name);
        }
    }

    /// <summary>
    /// Alle Keys sperren. Liest die App noch immer dieselbe kaputte Datei <paramref name="broken"/> (seit dem letzten Start nichts
    /// gespeichert), bleiben die seitdem eingegebenen frei. Lässt sich die Sperre nicht schreiben, gilt sie für diesen Lauf, und
    /// <see cref="Settle"/> holt das Schreiben nach.
    /// </summary>
    public void Engage(string broken)
    {
        lock (_gate)
        {
            var source = Checksum(broken);
            if (Read() is { } state && source.Length > 0 && state.Source == source)
            {
                return;
            }
            _memory = new State(source, new HashSet<string>(StringComparer.Ordinal));
            try
            {
                Write(_memory);
                _memory = null;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Bis zum Speichern (Settle) bleibt die kaputte Datei liegen: Der nächste Start sperrt wieder.
            }
        }
    }

    /// <summary>
    /// Vor dem Ersetzen der settings.json und nach dem Laden einer lesbaren: Eine nur gemerkte Sperre muss jetzt in die Datei, sonst
    /// wäre sie nach dem Neustart weg. Und was der Nutzer ab jetzt eingibt, gehört zum neuen Stand: Taucht dieselbe kaputte Datei
    /// noch einmal auf, ist das ein neuer Verlust.
    /// </summary>
    /// <exception cref="IOException">Nicht lesbar oder nicht schreibbar: Dann auch settings.json nicht ersetzen.</exception>
    /// <exception cref="UnauthorizedAccessException">Wie <see cref="IOException"/>.</exception>
    public void Settle()
    {
        lock (_gate)
        {
            if ((_memory ?? ReadFile()) is { } state && (_memory is not null || state.Source.Length > 0))
            {
                Write(state with { Source = "" });
                _memory = null;
            }
        }
    }

    /// <summary>Der Nutzer hat <paramref name="name"/> neu eingegeben.</summary>
    /// <exception cref="IOException">Die Sperre ließ sich nicht schreiben; der Key bleibt gesperrt.</exception>
    public void Lift(string name)
    {
        lock (_gate)
        {
            if (Read() is not { } state || state.Lifted.Contains(name))
            {
                return;
            }
            var next = state with { Lifted = state.Lifted.Append(name).ToHashSet(StringComparer.Ordinal) };
            if (_memory is not null)
            {
                _memory = next;
                return;
            }
            Write(next);
        }
    }

    /// <summary>Null = keine Sperre. Nur eine fehlende Datei heißt das; eine unlesbare sperrt alles.</summary>
    private State? Read()
    {
        if (_memory is not null)
        {
            return _memory;
        }
        try
        {
            return ReadFile();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new State("", new HashSet<string>(StringComparer.Ordinal));
        }
    }

    /// <summary>Der Stand der Datei; kaputter Inhalt sperrt alles.</summary>
    /// <exception cref="IOException">Datei gerade nicht lesbar.</exception>
    /// <exception cref="UnauthorizedAccessException">Kein Zugriff.</exception>
    private State? ReadFile()
    {
        try
        {
            if (DataFile.ReadOrNull(FilePath) is not { } json)
            {
                return null;
            }
            var file = JsonNode.Parse(json)!.AsObject();
            return new State((string?)file["source"] ?? "", file["lifted"]!.AsArray().Select(n => (string)n!).ToHashSet(StringComparer.Ordinal));
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or NullReferenceException
            or ArgumentException or FormatException)
        {
            return new State("", new HashSet<string>(StringComparer.Ordinal));
        }
    }

    private void Write(State state)
    {
        var file = new JsonObject
        {
            ["source"] = state.Source,
            ["lifted"] = new JsonArray([.. state.Lifted.Order(StringComparer.Ordinal).Select(n => (JsonNode)n)]),
        };
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var tmp = $"{FilePath}.{Guid.NewGuid():N}.tmp"; // CLI und App schreiben womöglich zugleich
        File.WriteAllText(tmp, file.ToJsonString());
        File.Move(tmp, FilePath, overwrite: true);
    }

    /// <summary>Leer = nicht lesbar: Dann zählt jeder Start als neue Datei.</summary>
    private static string Checksum(string path)
    {
        try
        {
            return Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }
}

/// <summary>
/// Die Key-Ablage des Nutzers hinter der <see cref="KeyLock"/>: Ein gesperrter Key gilt als nicht vorhanden. Direkt um die Ablage
/// und nicht erst in <see cref="Management.CompanySecretStore"/>, denn die Key-Felder lesen und verschieben eigene Keys an diesem vorbei.
/// </summary>
/// <param name="registered">Ist das Gerät laut Einstellungen bei einer Firma angemeldet? Dann gehört das Geräte-Token zu deren Adresse
/// (settings.json von Hand wiederhergestellt). Sonst ginge es an die nächste Adresse, die eine Datei setzt. Null = nein.</param>
internal sealed class LockedSecretStore(ISecretStore inner, KeyLock keys, Func<bool>? registered = null) : ISecretStore
{
    public string Kind => inner.Kind;

    public async Task<string?> GetAsync(string name, CancellationToken ct) =>
        Holds(name) ? null : await inner.GetAsync(name, ct).ConfigureAwait(false);

    public async Task<bool> ExistsAsync(string name, CancellationToken ct) =>
        !Holds(name) && await inner.ExistsAsync(name, ct).ConfigureAwait(false);

    public async Task SetAsync(string name, string value, CancellationToken ct)
    {
        await inner.SetAsync(name, value, ct).ConfigureAwait(false);
        keys.Lift(name);
    }

    public Task DeleteAsync(string name, CancellationToken ct) => inner.DeleteAsync(name, ct);

    private bool Holds(string name) => keys.Holds(name) && !(name == SecretNames.Device && registered?.Invoke() == true);
}
