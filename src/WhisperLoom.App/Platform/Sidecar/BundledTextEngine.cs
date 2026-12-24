using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Local;

namespace WhisperLoom.App.Platform.Sidecar;

/// <summary>
/// Mitgeliefertes Textmodell (<c>local.textEngine = "bundled"</c>, Rolle von Gemma/LiteRT auf Android): <c>llama-server</c>
/// startet bei Bedarf bzw. schon während der Aufnahme (<see cref="WarmUpAsync"/>), Vulkan und bei Fehler CPU, endet nach
/// Leerlauf, mit dem Modellwechsel und mit der App. Prompts und Nacharbeit wie online (<see cref="TextRefiner"/>), nur der
/// Transport ist lokal. Ordner: <c>&lt;lokal&gt;/text-models</c> und <c>&lt;lokal&gt;/llama-server</c>.
/// </summary>
public sealed class BundledTextEngine : ILocalRefiner, IAsyncDisposable
{
    public static string MsgModelMissing(TextModel m) => $"Lokales Textmodell {m.Label} fehlt — unter „Lokale Modelle“ laden";

    public const string MsgStartFailed = "Lokales Textmodell startet nicht";

    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(180);

    private readonly Func<WhisperLoomSettings> _settings;
    private readonly IRefinePromptBuilder _prompts;
    private readonly TextCleanup _cleanup;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Func<long> _deviceRam;
    private LlamaServerProcess? _server;
    private CancellationTokenSource? _idle;
    private VulkanBlock? _vulkanBlock;

    /// <param name="testModel">Nur Tests und Smokes (<c>--test-text-model</c>): GGUF-Datei statt Katalog-Modell.</param>
    /// <param name="deviceRam">Gesamter Arbeitsspeicher; Standard <see cref="TextModelCatalog.DeviceRamBytes"/>.</param>
    public BundledTextEngine(string localDir, Func<WhisperLoomSettings> settings, IRefinePromptBuilder prompts, TextCleanup cleanup,
        HttpClient? downloadHttp = null, string? testModel = null, Func<long>? deviceRam = null)
    {
        _settings = settings;
        _prompts = prompts;
        _cleanup = cleanup;
        _http = LoopbackClient.Create();
        _deviceRam = deviceRam ?? TextModelCatalog.DeviceRamBytes;        TestModel = testModel;
        Models = new ModelStore(Path.Combine(localDir, "text-models"));
        Release = new LlamaRelease(downloadHttp ?? _http, Path.Combine(localDir, "llama-server"));
    }

    /// <summary>Client für den Begleitprozess auf 127.0.0.1 (<see cref="LoopbackClient"/>).</summary>
    internal HttpClient LoopbackHttp => _http;

    public ModelStore Models { get; }

    public LlamaRelease Release { get; }

    public string? TestModel { get; }

    /// <summary>Leerlauf bis zum Ende des Begleitprozesses; null = aus den Einstellungen (Minuten).</summary>
    public TimeSpan? IdleTimeout { get; init; }

    /// <summary>Uhr der zeitlich begrenzten Vulkan-Sperre (Tests: <c>FakeTimeProvider</c>).</summary>
    internal TimeProvider Time { get; init; } = TimeProvider.System;

    private VulkanBlock _vulkan => _vulkanBlock ??= new VulkanBlock(Time);

    /// <summary>Architektur des Rechners (Tests: arm64).</summary>
    internal Func<System.Runtime.InteropServices.Architecture> Arch { get; init; } = () => System.Runtime.InteropServices.RuntimeInformation.OSArchitecture;

    /// <summary>Vulkan wird gerade übersprungen (nächster Start nur mit CPU).</summary>
    internal bool VulkanBlocked => _vulkan.Active;

    /// <summary>Der laufende Begleitprozess (null = keiner).</summary>
    public LlamaServerProcess? Server => _server;

    /// <summary>Das gewählte Katalog-Modell (<c>local.bundledModel</c>, "" = Empfehlung).</summary>
    public TextModel Selected => TextModelCatalog.ById(LocalSettings.Of(_settings()).BundledModel);

    public string ModelLabel => TestModel is not null ? Path.GetFileNameWithoutExtension(TestModel) : Selected.Id;

    /// <summary>Pfad der Modelldatei, oder warum es nicht geht (Datei fehlt, zu wenig Arbeitsspeicher).</summary>
    public (string Path, string? Error) Model()
    {
        if (TestModel is not null)
        {
            return (TestModel, WhisperModels.CheckFile(TestModel) == WhisperModels.FileCheck.Ok ? null : MsgStartFailed);
        }
        var model = Selected;
        if (!TextModelCatalog.Fits(model, _deviceRam())) return ("", TextModelCatalog.MsgTooLittleRam(model));
        return Models.IsInstalled(model.File) ? (Models.File(model.File), null) : ("", MsgModelMissing(model));
    }

    public Task<bool> IsReadyAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        // Vertrag „prüft Modell und Startbarkeit“ (docs/contracts.md): llama-server gibt es nur für x64 (Hinweis 10).
        return Task.FromResult(Model().Error is null && Arch() == System.Runtime.InteropServices.Architecture.X64);
    }

    public async Task<string> RefineAsync(string raw, string language, Refinement refinement, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(raw) || refinement.Mode == RefineMode.Off) return raw;
        var server = await EnsureServerAsync(ct).ConfigureAwait(false);
        try
        {
            // Der eigene llama-server verlangt das Zufalls-Token seines Starts (LlamaServerProcess.ApiKey).
            var access = LocalServerRefiner.Access(new LocalServer { Name = ModelLabel, Kind = "text", BaseUrl = server.BaseUrl, Model = ModelLabel }, ModelLabel) with { ApiKey = server.ApiKey };
            return await LocalServerRefiner.RefineAtAsync(_http, access, raw, language, refinement, _prompts, _cleanup, ct).ConfigureAwait(false);
        }
        finally
        {
            ScheduleIdleStop(LocalSettings.Of(_settings()).IdleMinutes);
        }
    }

    /// <summary>
    /// Ein Startversuch des Begleitprozesses ist gescheitert (je Variante einmal, auch wenn danach die CPU rechnet): für das
    /// Log der App. Download- und Dateifehler zählen nicht dazu.
    /// </summary>
    internal Action<SidecarStartException>? StartFailed { get; set; }

    /// <summary>Vorladen gescheitert (Modell fehlt, Prozess startet nicht): für das Log der App; der Nutzer sieht nichts Neues.</summary>
    internal Action<Exception>? WarmUpFailed { get; set; }

    /// <summary>Vorladen während der Aufnahme: startet den Begleitprozess, Fehler zeigen sich erst beim Verbessern.</summary>
    public async Task WarmUpAsync(CancellationToken ct)
    {
        try
        {
            await EnsureServerAsync(ct).ConfigureAwait(false);
            ScheduleIdleStop(LocalSettings.Of(_settings()).IdleMinutes);
        }
        catch (OperationCanceledException)
        {
        }
        catch (LocalNotAvailableException e)
        {
            // Beim Verbessern kommt die Meldung (Rohtext + Hinweis); hier nur fürs Log (Kompass 01a2145a-bb06).
            WarmUpFailed?.Invoke(e);
        }
    }

    /// <exception cref="LocalNotAvailableException">Modell fehlt, zu wenig RAM, oder weder Vulkan noch CPU starten.</exception>
    public async Task<LlamaServerProcess> EnsureServerAsync(CancellationToken ct, DownloadProgress? progress = null)
    {
        var (path, error) = Model();
        if (error is not null) throw new LocalNotAvailableException(error);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _idle?.Cancel();
            // Weiterverwenden nur, solange der eigene Prozess den Port allein hält (Audit F8); sonst Neustart auf neuem Port.
            if (_server is { HasExited: false } running && running.Model == path && running.OwnsPort()) return running;
            await StopCoreAsync().ConfigureAwait(false);
            if (LocalSettings.Of(_settings()).Backend != "cpu" && !_vulkan.Active)
            {
                try
                {
                    return _server = await StartAsync(SidecarVariant.Vulkan, path, progress, ct).ConfigureAwait(false);
                }
                catch (Exception e) when (IsStartFailure(e) && !ct.IsCancellationRequested)
                {
                    _vulkan.Failed(e); // Startfehler: Sitzung auf CPU; Download/Netz: 10 min
                    if (e is SidecarStartException start) StartFailed?.Invoke(start);
                }
            }
            try
            {
                return _server = await StartAsync(SidecarVariant.Cpu, path, progress, ct).ConfigureAwait(false);
            }
            catch (Exception e) when (IsStartFailure(e) && !ct.IsCancellationRequested)
            {
                if (e is SidecarStartException start) StartFailed?.Invoke(start);
                throw new LocalNotAvailableException($"{MsgStartFailed}: {e.Message}");
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task StopAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        _http.Dispose();
        _gate.Dispose();
    }

    private static bool IsStartFailure(Exception e) =>
        e is SidecarStartException or DownloadException or IOException or UnauthorizedAccessException or HttpRequestException;

    private async Task<LlamaServerProcess> StartAsync(SidecarVariant variant, string model, DownloadProgress? progress, CancellationToken ct)
    {
        var exe = await Release.EnsureAsync(variant, progress, ct).ConfigureAwait(false);
        return await LlamaServerProcess.StartAsync(exe, model, _http, gpu: variant == SidecarVariant.Vulkan, StartTimeout, ct).ConfigureAwait(false);
    }

    private async Task StopCoreAsync()
    {
        _idle?.Cancel();
        _idle = null;
        if (_server is { } server)
        {
            _server = null;
            await server.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Ende nach Leerlauf (TS-WBERICHT Hinweis 6): Hat ein Verbessern oder Vorladen den Prozess übernommen, während dieser
    /// Timer am Gate wartete (<see cref="EnsureServerAsync"/> bricht ihn ab bzw. ein neuer Timer ersetzt ihn), läuft er weiter.
    /// </summary>
    private async Task StopIfIdleAsync(CancellationTokenSource idle)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (ReferenceEquals(_idle, idle) && !idle.IsCancellationRequested)
            {
                await StopCoreAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Tests: Gate der Übernahme, aktueller Leerlauf-Timer und seine Aufgabe.</summary>
    internal SemaphoreSlim Gate => _gate;

    internal CancellationTokenSource? Idle => _idle;

    internal Task IdleTask { get; private set; } = Task.CompletedTask;

    internal void ScheduleIdleStop(int minutes)
    {
        var idle = new CancellationTokenSource();
        Interlocked.Exchange(ref _idle, idle)?.Cancel();
        var delay = IdleTimeout ?? TimeSpan.FromMinutes(minutes > 0 ? minutes : LocalSettings.DefaultIdleMinutes);
        IdleTask = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delay, idle.Token).ConfigureAwait(false);
                await StopIfIdleAsync(idle).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
        });
    }
}
