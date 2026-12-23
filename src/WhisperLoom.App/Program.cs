using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Avalonia;
using Velopack;
using WhisperLoom.App.Cli;
using WhisperLoom.App.Instance;
using WhisperLoom.App.Secrets;
using WhisperLoom.App.Updates;

namespace WhisperLoom.App;

internal static class Program
{
    /// <summary>Start der ersten Instanz: Optionen, Verb und der gehaltene Lock. null in Tests.</summary>
    internal static (CliRequest Request, FileStream Lock)? Startup { get; private set; }

    // Doku: Context7 /avaloniaui/avalonia-docs, docs/fundamentals/application-lifetimes.md (abgerufen 2026-10-30).
    // Vor BuildAvaloniaApp keine Avalonia-Typen verwenden: der SynchronizationContext steht noch nicht.
    [STAThread]
    public static int Main(string[] args)
    {
        // Velopack zuerst: Installer- und Update-Hooks (--veloapp-*) erledigt es selbst und beendet den Prozess.
        // Kein Auto-Anwenden beim Start: ein Update wird nur nach Bestätigung bzw. per "update" installiert.
        // Doku: docs.velopack.io/getting-started/csharp, docs.velopack.io/integrating/hooks (abgerufen 2026-11-01).
        // Deinstallation: Autostart-Eintrag entfernen, sonst startet die Anmeldung eine gelöschte Datei. FastCallback läuft
        // nur unter Windows, danach beendet Velopack den Prozess (Limit 30 s).
        // Doku: Velopack 1.2.161 XML-Doku VelopackApp.OnBeforeUninstallFastCallback (NuGet-Paket, abgerufen 2026-11-06;
        // Context7 in dieser Session nicht verfügbar).
        var velopack = VelopackApp.Build();
        if (OperatingSystem.IsWindows())
        {
            velopack = velopack.OnBeforeUninstallFastCallback(_ => Setup.Autostart.RemoveOnUninstall(Setup.Autostart.ForCurrentOs()));
        }
        velopack.SetAutoApplyOnStartup(false).Run();
        UseUtf8WhenRedirected();

        CliRequest request;
        try
        {
            request = CommandLine.Parse(args);
        }
        catch (UsageException e)
        {
            AttachParentConsole();
            Console.Error.WriteLine(e.Message);
            Console.Error.WriteLine(CommandLine.Usage);
            return 2;
        }

        if (request.Verb is not null)
        {
            AttachParentConsole();
        }
        InstanceEndpoint endpoint;
        try
        {
            endpoint = new InstanceEndpoint(request.Options.DataDir);
        }
        catch (IOException e)
        {
            // Kein privater Socket-Ordner (Linux, siehe InstanceEndpoint.RuntimeDir): klare Meldung statt Absturz.
            AttachParentConsole();
            Console.Error.WriteLine(e.Message);
            return 1;
        }
        if (request.IsLocal)
        {
            return request.Verb switch
            {
                "bench" => RunBench(request),
                "key" => RunKeyCommand(request),
                "version" => RunVersion(),
                "usage" => RunUsage(Console.Out),
                "update" => RunUpdate(request),
                "join" => RunJoin(request, endpoint),
                _ => RunSyncCommand(request, endpoint),
            };
        }

        if (request.NeedsRunningInstance)
        {
            // Nie den Lock nehmen: sonst hielte ein status-Aufruf eine gerade startende Instanz für die zweite.
            if (Forward(endpoint, request, attempts: 1, Console.Out, Console.Error) is { } code)
            {
                return code;
            }
            Console.WriteLine(request.Json ? "{\"running\":false}" : "WhisperLoom läuft nicht.");
            return 3;
        }
        var instanceLock = endpoint.TryAcquireLock();
        if (instanceLock is null)
        {
            if (Forward(endpoint, request, attempts: 50, Console.Out, Console.Error) is { } code)
            {
                return code;
            }
            Console.Error.WriteLine("WhisperLoom antwortet nicht.");
            return 1;
        }

        Startup = (request, instanceLock);
        RepairAutostart(request.Options);
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, Avalonia.Controls.ShutdownMode.OnExplicitShutdown);
    }

    // Wird auch vom Designer-Previewer genutzt.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect();

    /// <summary>
    /// Reicht das Verb an die laufende Instanz weiter; ohne Verb holt sie die Bühnenansicht nach vorn. Wiederholt wird nur
    /// das Verbinden. Steht die Verbindung, geht der Befehl genau einmal hinaus: Fehlt danach die Antwort, kann er längst
    /// laufen (Aufnahme, bezahlter Modellaufruf), und ein zweites Senden führte ihn noch einmal aus.
    /// </summary>
    /// <param name="attempts">Verbindungsversuche im Abstand von 100 ms (die erste Instanz kann gerade erst starten).</param>
    /// <param name="answerTimeout">Wartezeit auf die Antwort; Standard 10 Minuten, weil stop auf die Pipeline wartet.</param>
    /// <returns>Exit-Code (1 auch, wenn keine lesbare Antwort kam), oder null, wenn keine Instanz erreichbar ist.</returns>
    internal static int? Forward(InstanceEndpoint endpoint, CliRequest request, int attempts, TextWriter output, TextWriter error,
        TimeSpan? answerTimeout = null)
    {
        if (Connect(endpoint, attempts) is not { } stream)
        {
            return null;
        }
        if (SendAsync(stream, request, answerTimeout ?? TimeSpan.FromMinutes(10)).GetAwaiter().GetResult() is not { } response)
        {
            error.WriteLine($"Die Verbindung zu WhisperLoom stand, aber auf „{VerbOf(request)}“ kam keine lesbare Antwort. "
                + "Dieser Befehl wurde nicht wiederholt; möglicherweise wurde er trotzdem ausgeführt.");
            return 1;
        }
        if (request.Json)
        {
            output.WriteLine(response.Status?.ToJsonString(new JsonSerializerOptions { WriteIndented = false }) ?? "{}");
        }
        else if (request.Verb == "status" && response.Status is { } s)
        {
            output.WriteLine($"state={s["state"]} stage={s["stage"]} language={s["language"]}");
        }
        else
        {
            output.WriteLine(response.Message);
        }
        return response.Ok ? 0 : 1;
    }

    private static string VerbOf(CliRequest request) => request.Verb ?? "show";

    private static Stream? Connect(InstanceEndpoint endpoint, int attempts)
    {
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            if (attempt > 0)
            {
                Thread.Sleep(100);
            }
            if (endpoint.TryConnectAsync(TimeSpan.FromSeconds(1), CancellationToken.None).GetAwaiter().GetResult() is { } stream)
            {
                return stream;
            }
        }
        return null;
    }

    /// <summary>Schickt den Befehl einmal und schließt die Verbindung. null = keine lesbare Antwort (Abbruch, Zeitlimit, zu lang).</summary>
    private static async Task<IpcResponse?> SendAsync(Stream stream, CliRequest request, TimeSpan answerTimeout)
    {
        await using (stream)
        {
            using var cts = new CancellationTokenSource(answerTimeout);
            try
            {
                await IpcProtocol.WriteAsync(stream, new IpcRequest(VerbOf(request), request.Args), cts.Token);
                return await IpcProtocol.ReadAsync<IpcResponse>(stream, cts.Token);
            }
            catch (Exception e) when (e is IOException or OperationCanceledException)
            {
                return null;
            }
        }
    }

    /// <summary><c>key set|delete &lt;name&gt;</c> über <see cref="KeyCommand"/>; gesperrte Keys der Richtlinie werden abgelehnt.</summary>
    private static int RunKeyCommand(CliRequest request)
    {
        var (action, name) = (request.Args[0], request.Args[1]);
        try
        {
            var store = SecretStoreFactory.CreateAsync(request.Options.DataDir, request.Options.SecretPrefix, CancellationToken.None)
                .GetAwaiter().GetResult();
            return KeyCommand.RunAsync(action, name, () => Console.In.ReadToEnd(), store, request.Options.DataDir, Console.Out, Console.Error,
                    CancellationToken.None)
                .GetAwaiter().GetResult();
        }
        catch (Exception e) when (e is ArgumentException or IOException)
        {
            Console.Error.WriteLine(e.Message);
            return 1;
        }
    }

    /// <summary><c>bench</c>: Messung der lokalen Erkennung, ohne App-Instanz (Begleitprozess endet mit dem Befehl).</summary>
    private static int RunBench(CliRequest request)
    {
        try
        {
            return Platform.Sidecar.Bench.RunAsync(request, Console.Out, CancellationToken.None).GetAwaiter().GetResult();
        }
        catch (Exception e) when (e is Core.Local.DownloadException or Core.Contracts.LocalNotAvailableException
                                      or Core.Contracts.ApiNetworkException or Core.Contracts.ApiHttpException or IOException)
        {
            Console.Error.WriteLine($"bench: {e.GetType().Name}: {e.Message}");
            return 1;
        }
    }

    /// <summary><c>--help</c> bzw. <c>-h</c>: Aufrufübersicht auf stdout, Exit 0, ohne Instanz (W3-PERF N8).</summary>
    internal static int RunUsage(TextWriter output)
    {
        output.WriteLine(CommandLine.Usage);
        return 0;
    }

    /// <summary>
    /// Beim Start der ersten Instanz: zeigt der Autostart-Eintrag auf eine andere Datei (z. B. den Dev-Build vor der
    /// Installation), auf diese installierte App umschreiben. Nie im Testbetrieb (Test-Audio, Ausgabedatei, Test-Präfix).
    /// </summary>
    private static void RepairAutostart(AppOptions options)
    {
        if (options.TestAudio is not null || options.OutputFile is not null || options.SecretPrefix != AppOptions.DefaultSecretPrefix)
        {
            return;
        }
        var status = Setup.Autostart.Repair(Setup.Autostart.ForCurrentOs(), new VelopackUpdateClient(feed: null, restartArgs: []).IsInstalled);
        new Services.AppLog(options.DataDir).Event("autostart.repair", ("status", status));
    }

    private static int RunVersion()
    {
        Console.WriteLine($"WhisperLoom {AppVersion.Current}");
        return 0;
    }

    /// <summary><c>update [--feed &lt;ordner|url&gt;]</c>: prüft, lädt und installiert ohne Neustart.</summary>
    private static int RunUpdate(CliRequest request)
    {
        var log = new Services.AppLog(request.Options.DataDir);
        Core.Settings.PolicySettings policy;
        try
        {
            policy = new Services.PolicyStore(request.Options.DataDir).Load();
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            Console.Error.WriteLine($"update: policy.json unlesbar ({e.GetType().Name}).");
            return 1;
        }
        // W3-CHAN: eingestellter Update-Kanal; unlesbare settings.json → Stabil.
        var preferences = UpdatePreferences.Default;
        try
        {
            preferences = UpdatePreferences.From(Services.SettingsStore.Desktop(new Services.SettingsStore(request.Options.DataDir).Load()));
        }
        catch (Exception e) when (e is JsonException or IOException)
        {
            // Stabil bleibt.
        }
        var client = new VelopackUpdateClient(request.Args.Count > 0 ? request.Args[0] : null, []);
        return UpdateCommand.RunAsync(client, policy, log, Console.Out, Console.Error, CancellationToken.None, preferences).GetAwaiter().GetResult();
    }

    /// <summary><c>join</c> (W2-ENR) im eigenen Prozess (Token nie über die IPC); danach lädt eine laufende Instanz neu und gleicht ab.</summary>
    private static int RunJoin(CliRequest request, InstanceEndpoint endpoint)
    {
        int code;
        try
        {
            var dataDir = request.Options.DataDir;
            var user = SecretStoreFactory.CreateAsync(dataDir, request.Options.SecretPrefix, CancellationToken.None).GetAwaiter().GetResult();
            var company = Management.ManagementFactory.CompanyStoreAsync(dataDir, request.Options.SecretPrefix, CancellationToken.None)
                .GetAwaiter().GetResult();
            Services.DesktopSettings desktop;
            try
            {
                desktop = Services.SettingsStore.Desktop(new Services.SettingsStore(dataDir).Load());
            }
            catch (Exception e) when (e is JsonException or NotSupportedException)
            {
                desktop = new Services.DesktopSettings(); // JoinCommand meldet die kaputte Datei selbst
            }
            using var http = Services.HttpClients.Create(desktop);
            code = JoinCommand.RunAsync(dataDir, request.Args[0], request.Args[1], request.Args[2], user, company, http, Console.Out,
                Console.Error, CancellationToken.None).GetAwaiter().GetResult();
        }
        catch (Exception e) when (e is ArgumentException or IOException)
        {
            Console.Error.WriteLine($"error {e.GetType().Name}");
            return 1;
        }
        if (code == 0)
        {
            Forward(endpoint, request with { Verb = "reload", Args = [], Json = false }, attempts: 1, Console.Out, Console.Error);
        }
        return code;
    }

    /// <summary>
    /// <c>provision</c>, <c>import</c>, <c>export</c> im eigenen Prozess; danach lädt eine laufende Instanz Einstellungen
    /// und Richtlinie neu (sonst überschriebe sie die Datei beim nächsten Speichern mit ihrem alten Stand).
    /// </summary>
    private static int RunSyncCommand(CliRequest request, InstanceEndpoint endpoint)
    {
        int code;
        try
        {
            var store = SecretStoreFactory.CreateAsync(request.Options.DataDir, request.Options.SecretPrefix, CancellationToken.None)
                .GetAwaiter().GetResult();
            code = new SyncCommands(request.Options.DataDir, store, Console.Out, Console.Error)
                .RunAsync(request.Verb!, request.Args[0], request.DryRun, CancellationToken.None).GetAwaiter().GetResult();
        }
        catch (Exception e) when (e is ArgumentException or IOException)
        {
            Console.Error.WriteLine($"error {e.Message}");
            return 1;
        }
        if (code == 0 && request.Verb is "provision" or "import" && !request.DryRun)
        {
            Forward(endpoint, request with { Verb = "reload", Args = [], Json = false }, attempts: 1, Console.Out, Console.Error);
        }
        return code;
    }

    /// <summary>
    /// WinExe hat keine Konsole: für CLI-Aufrufe aus einer Konsole an die des Aufrufers hängen. Mit umgeleiteten
    /// Handles (Skripte, Smokes) ist das unnötig, die erbt der Prozess.
    /// </summary>
    // Doku: learn.microsoft.com/windows/console/attachconsole (abgerufen 2026-10-30).
    private static void AttachParentConsole()
    {
        if (OperatingSystem.IsWindows() && !Console.IsOutputRedirected)
        {
            AttachConsole(-1);
        }
    }

    /// <summary>
    /// Umgeleitete Ausgabe (Skripte, Smokes) als UTF-8 ohne BOM. Ohne das schreibt .NET unter Windows in der
    /// Konsolen-Codepage (cp1252), und Umlaute in <c>warn</c>/<c>error</c>-Zeilen kommen als Ersatzzeichen an.
    /// Eine echte Konsole bleibt unberührt: <c>Console.OutputEncoding</c> setzen würde die Codepage des Aufrufers ändern.
    /// </summary>
    // Doku: learn.microsoft.com/dotnet/api/system.console.setout und .../system.console.outputencoding (abgerufen 2026-11-02).
    private static void UseUtf8WhenRedirected()
    {
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        if (Console.IsOutputRedirected)
        {
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true });
        }
        if (Console.IsErrorRedirected)
        {
            Console.SetError(new StreamWriter(Console.OpenStandardError(), utf8) { AutoFlush = true });
        }
    }

#pragma warning disable SYSLIB1054 // DllImport reicht hier; LibraryImport bräuchte AllowUnsafeBlocks.
    [DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int processId);
#pragma warning restore SYSLIB1054
}
