namespace WhisperLoom.App.Cli;

/// <summary>Was ein Prozessstart verlangt: ein CLI-Verb (oder keins) plus Start- und Test-Schalter.</summary>
/// <param name="Verb">null = nur starten bzw. die laufende Instanz zeigen.</param>
/// <param name="Args">Argumente des Verbs, z. B. <c>["next"]</c> bei <c>stage next</c>.</param>
/// <param name="DryRun"><c>import --dry-run</c>: nur die Vorschau ausgeben.</param>
internal sealed record CliRequest(string? Verb, IReadOnlyList<string> Args, AppOptions Options, bool Json, bool DryRun = false)
{
    /// <summary>Verben, die eine laufende Instanz voraussetzen und keine starten.</summary>
    public bool NeedsRunningInstance => Verb is "stop" or "cancel" or "stage" or "status" or "pause" or "resume" or "quit"
        or "reprocess" or "reinsert" or "recent-insert" or "history-copy" or "focus-probe" or "retry" or "sync";

    /// <summary>Verben, die der aufrufende Prozess selbst erledigt (Key nie über die IPC).</summary>
    public bool IsLocal => Verb is "key" or "bench" or "provision" or "import" or "export" or "version" or "update" or "join" or "usage";
}

/// <summary>Start- und Test-Schalter. Gelten nur für die erste Instanz; ein zweiter Start nutzt sie zum Finden.</summary>
/// <param name="DataDir">Datenordner (Einstellungen, Verlauf, Log). Bestimmt auch, welche Instanz gemeint ist.</param>
/// <param name="TestAudio">WAV statt Mikrofon (Tests, Smokes).</param>
/// <param name="OutputFile">Ausgabe-Senke statt Zwischenablage (Tests, Smokes).</param>
/// <param name="SecretPrefix">Präfix der Key-Ablage, Standard <c>WhisperLoom:</c>; Tests nutzen <c>WhisperLoom-Test-&lt;id&gt;:</c>.</param>
/// <param name="Hotkeys">Schalter <c>--hotkeys</c>: globale Tastenkürzel (Windows) auch im Testbetrieb. Ohne ihn sind sie mit
/// <c>--test-audio</c> bzw. <c>--output-file</c> aus, damit Smokes nie Tasten des Nutzers abfangen.</param>
/// <param name="TestTextModel">W2-LOCAL, nur Tests und Smokes: GGUF-Datei für das mitgelieferte Textmodell statt des Katalog-Modells.</param>
internal sealed record AppOptions(string DataDir, string? TestAudio = null, string? OutputFile = null, string SecretPrefix = AppOptions.DefaultSecretPrefix, bool Hotkeys = false,
    string? TestTextModel = null)
{
    /// <summary>Globale Tastenkürzel installieren: im Normalbetrieb immer, im Testbetrieb nur mit <c>--hotkeys</c>.</summary>
    public bool HotkeysActive => Hotkeys || (TestAudio is null && OutputFile is null);

    public const string DefaultSecretPrefix = "WhisperLoom:";

    /// <summary>Windows: %APPDATA%\WhisperLoom; Linux: $XDG_CONFIG_HOME/whisperloom bzw. ~/.config/whisperloom.</summary>
    public static string DefaultDataDir()
    {
        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WhisperLoom");
        }
        var config = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (string.IsNullOrEmpty(config))
        {
            config = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        }
        return Path.Combine(config, "whisperloom");
    }
}

/// <summary>Fehler in der Befehlszeile; die Meldung geht an stderr, Exit-Code 2.</summary>
internal sealed class UsageException(string message) : Exception(message);

/// <summary>Zerlegt die Befehlszeile. Verben: toggle, start, stop, cancel, pause, resume, stage next|&lt;name&gt;, status [--json], show, setup,
/// settings, help (wie Tray → Einstellungen bzw. Hilfe; auch Messzugang für Performance-Messungen), key set|delete &lt;name&gt;, quit,
/// reprocess [&lt;modus&gt; [&lt;id&gt;]], reinsert, recent-insert &lt;n&gt; (WLD-P5b), history-copy &lt;n&gt; (W2-OUT: wie „Kopieren“ im Verlauf), focus-probe (W2-OUT: Fokus-Klasse des Vordergrundfensters, nur lesen).</summary>
internal static class CommandLine
{
    public const string Usage =
        "Aufruf: WhisperLoom [toggle|start|stop|cancel|pause|resume|stage next|stage <name>|status [--json]|show|setup|settings|help|quit|key set <name>|key delete <name>]\n" +
        "        [provision <datei>|import <datei> [--dry-run]|export <datei>]\n" +
        "        [reprocess [<modus> [<id>]]|reinsert|recent-insert <n>|history-copy <n>|focus-probe|retry]\n" +
        "        [process-selection [--stage <modus>]]\n" +
        "        [join --server <url> --code <code> [--device-name <name>]|sync|whisperloom://join?server=<url>&code=<code>]\n" +
        "        [--data-dir <pfad>] [--test-audio <wav>] [--output-file <pfad>] [--secret-prefix <präfix>] [--hotkeys] [--test-text-model <gguf>]\n" +
        "        WhisperLoom bench --model <tiny|base|small|large-v3-turbo> --seconds <n> [--backend auto|cpu]\n" +
        "        WhisperLoom --version | --help | -h | update [--feed <ordner|url>]";

    private static readonly HashSet<string> Verbs =
        ["toggle", "start", "stop", "cancel", "pause", "resume", "stage", "status", "show", "setup", "settings", "help", "key", "quit", "bench", "provision", "import", "export",
         "reprocess", "reinsert", "recent-insert", "history-copy", "focus-probe", "retry", "update", "join", "sync",
         "process-selection"];

    /// <summary>Schalter des Verbs <c>bench</c>; sie landen samt Wert in <see cref="CliRequest.Args"/>.</summary>
    private static readonly HashSet<string> BenchSwitches = ["--model", "--seconds", "--backend"];

    /// <summary>Schalter des Verbs <c>join</c> (W2-ENR); Werte gehen über <see cref="JoinArgs"/> in <see cref="CliRequest.Args"/>.</summary>
    private static readonly HashSet<string> JoinSwitches = ["--server", "--code", "--device-name"];

    public static CliRequest Parse(IReadOnlyList<string> args)
    {
        string? dataDir = null, testAudio = null, outputFile = null, prefix = null, feed = null, testTextModel = null, stage = null;
        var json = false;
        var hotkeys = false;
        var dryRun = false;
        var version = false;
        var help = false;
        var positional = new List<string>();
        var benchArgs = new List<string>();
        var joinArgs = new List<string>();
        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (BenchSwitches.Contains(a))
            {
                benchArgs.Add(a);
                benchArgs.Add(Value(args, ref i, a));
                continue;
            }
            if (JoinSwitches.Contains(a))
            {
                joinArgs.Add(a);
                joinArgs.Add(Value(args, ref i, a));
                continue;
            }
            switch (a)
            {
                case "--data-dir": dataDir = Value(args, ref i, a); break;
                case "--test-audio": testAudio = Value(args, ref i, a); break;
                case "--output-file": outputFile = Value(args, ref i, a); break;
                case "--test-text-model": testTextModel = Value(args, ref i, a); break;
                case "--secret-prefix": prefix = Value(args, ref i, a); break;
                case "--json": json = true; break;
                case "--hotkeys": hotkeys = true; break;
                case "--dry-run": dryRun = true; break;
                case "--version": version = true; break;
                // W3-PERF N8: Aufrufübersicht (Exit 0); das Verb help öffnet dagegen das Hilfefenster.
                case "--help" or "-h": help = true; break;
                case "--feed": feed = Value(args, ref i, a); break;
                case "--stage": stage = Value(args, ref i, a); break;
                default:
                    if (a.StartsWith("--", StringComparison.Ordinal))
                    {
                        // Ohne den Wert: In „--server=https://nutzer:passwort@…“, „--code=…“ oder "--code …" als einem Argument steht
                        // dort ein Geheimnis. Hinter --server und --code zählt deshalb kein Zeichen, auch kein „,“ oder geschütztes Leerzeichen.
                        var known = JoinSwitches.FirstOrDefault(s => a.StartsWith(s, StringComparison.OrdinalIgnoreCase));
                        throw new UsageException($"Unbekannter Schalter: {(known is null ? a.Split(['=', ':', ' '], 2)[0] : a[..known.Length])}");
                    }
                    positional.Add(a);
                    break;
            }
        }

        if (prefix is not null && !prefix.StartsWith("WhisperLoom", StringComparison.Ordinal))
        {
            throw new UsageException("--secret-prefix muss mit \"WhisperLoom\" beginnen.");
        }
        var options = new AppOptions(
            Path.GetFullPath(dataDir ?? AppOptions.DefaultDataDir()),
            testAudio is null ? null : Path.GetFullPath(testAudio),
            outputFile is null ? null : Path.GetFullPath(outputFile),
            prefix ?? AppOptions.DefaultSecretPrefix,
            hotkeys,
            testTextModel is null ? null : Path.GetFullPath(testTextModel));

        if (help)
        {
            return new CliRequest("usage", [], options, json);
        }
        if (version)
        {
            return new CliRequest("version", [], options, json);
        }
        if (feed is not null && positional is not ["update", ..])
        {
            throw new UsageException("--feed gilt nur für update.");
        }
        if (stage is not null && positional is not ["process-selection", ..])
        {
            throw new UsageException("--stage gilt nur für process-selection.");
        }
        if (joinArgs.Count > 0 && positional is not ["join", ..])
        {
            throw new UsageException($"{joinArgs[0]} gilt nur für join.");
        }
        if (positional.Count == 0)
        {
            return new CliRequest(null, [], options, json);
        }
        if (positional.Any(p => p.StartsWith(Management.JoinLink.Scheme + ":", StringComparison.OrdinalIgnoreCase)) && args.Count != 1)
        {
            // Härtung: Ein Link kommt vom URL-Schema immer allein ("<exe>" "%1"); weitere Schalter (z. B. --data-dir) nie annehmen.
            throw new UsageException("Einladungslink ohne weitere Argumente aufrufen.");
        }
        if (positional is [var link] && link.StartsWith(Management.JoinLink.Scheme + ":", StringComparison.OrdinalIgnoreCase))
        {
            // Einladungslink (URL-Schema): öffnet den Assistenten mit Server und Code vorbelegt.
            var join = Management.JoinLink.TryParse(link) ?? throw new UsageException("Einladungslink ohne server bzw. code.");
            return new CliRequest("setup", [join.Server, join.Code], options, json);
        }
        var verb = positional[0];
        if (!Verbs.Contains(verb))
        {
            // Nur ein vertippter Befehl steht da, keine Adresse und kein Firmencode (16 Zeichen, dazu Bindestriche).
            var isTypo = Verbs.Contains(verb.ToLowerInvariant()) ||
                (verb.Length > 0 && verb.All(c => char.IsAsciiLetterLower(c) || c == '-') && verb.Count(char.IsAsciiLetterLower) < 16);
            throw new UsageException($"Unbekannter Befehl: {(isTypo ? verb : "***")}");
        }
        var rest = positional.Skip(1).ToList();
        var expected = verb switch
        {
            "stage" or "recent-insert" or "history-copy" => 1,
            "reprocess" when rest.Count <= 2 => rest.Count, // ohne Modus: der, der gerade gilt
            "key" => 2,
            "provision" or "import" or "export" => 1,
            "join" when joinArgs.Count == 0 => 2,
            _ => 0,
        };
        if (rest.Count != expected)
        {
            throw new UsageException($"Falsche Argumente für {verb}.");
        }
        if (verb == "key" && rest[0] is not ("set" or "delete"))
        {
            throw new UsageException("key kennt nur set und delete.");
        }
        if (benchArgs.Count > 0 && verb != "bench")
        {
            throw new UsageException($"{benchArgs[0]} gilt nur für bench.");
        }
        if (verb == "bench")
        {
            if (!double.TryParse(Arg(benchArgs, "--seconds") ?? "10", System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var seconds) || seconds is <= 0 or > 3600)
            {
                throw new UsageException("--seconds braucht eine Zahl zwischen 0 und 3600.");
            }
            if (Arg(benchArgs, "--backend") is { } backend && backend is not ("auto" or "cpu"))
            {
                throw new UsageException("--backend kennt nur auto und cpu.");
            }
            return new CliRequest(verb, benchArgs, options, json);
        }
        if (verb == "join")
        {
            return new CliRequest(verb, JoinArgs(rest, joinArgs), options, json);
        }
        if (verb == "process-selection")
        {
            // Markierung verarbeiten (W2-SEL): ohne --stage Stufen-Wähler, sonst sofort mit dieser Stufe.
            return new CliRequest(verb, stage is null ? [] : [stage], options, json);
        }
        if (dryRun && verb != "import")
        {
            throw new UsageException("--dry-run gibt es nur für import.");
        }
        if (verb is "provision" or "import" or "export")
        {
            rest = [Path.GetFullPath(rest[0])];
        }
        if (verb == "update" && feed is not null)
        {
            // Ordner oder URL eines Velopack-Feeds; Ordner absolut, URLs unverändert. http nur zu localhost (W2-FIX N-18:
            // sonst könnte jeder im Netz ein Update unterschieben, die SHA-256 stehen im selben Feed).
            if (feed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !IsLoopbackUrl(feed))
            {
                throw new UsageException("--feed: http nur für localhost; sonst https:// oder ein Ordner.");
            }
            rest = [feed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || feed.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                ? feed
                : Path.GetFullPath(feed)];
        }
        return new CliRequest(verb, rest, options, json, dryRun);
    }

    /// <summary>localhost bzw. eine Loopback-Adresse (127.0.0.0/8, ::1).</summary>
    private static bool IsLoopbackUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.IsLoopback || string.Equals(u.Host, "localhost", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// <c>join</c>: <c>[server, code, deviceName]</c> aus <c>--server/--code/--device-name</c> oder positional
    /// (<c>join &lt;url&gt; &lt;code&gt;</c>, Form aus <c>docs/server-api.md</c>); deviceName "" = Rechnername.
    /// </summary>
    private static List<string> JoinArgs(List<string> positional, List<string> switches)
    {
        var server = positional.Count == 2 ? positional[0] : Arg(switches, "--server");
        var code = positional.Count == 2 ? positional[1] : Arg(switches, "--code");
        if (string.IsNullOrWhiteSpace(server) || string.IsNullOrWhiteSpace(code))
        {
            throw new UsageException("join braucht --server <url> und --code <code>.");
        }
        return [server, code, Arg(switches, "--device-name") ?? ""];
    }

    private static string? Arg(List<string> args, string name)
    {
        var i = args.IndexOf(name);
        return i >= 0 ? args[i + 1] : null;
    }

    private static string Value(IReadOnlyList<string> args, ref int i, string name)
    {
        if (i + 1 >= args.Count)
        {
            throw new UsageException($"{name} braucht einen Wert.");
        }
        i++;
        return args[i];
    }
}
