using System.Text.Json.Nodes;
using WhisperLoom.App.Services;
using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.History;
using WhisperLoom.Core.Tests.Support;

namespace WhisperLoom.App.Tests;

/// <summary>
/// FOLGE-REPROCESS-LOG: Die reprocess-Logzeile nennt wie die dictation-Zeile (<see cref="TruncatedRefineLogTest"/>) die
/// Fehlerklasse beim Glätten (<c>refineErrorClass</c>), genau einmal je Vorgang und nur als Metadatum. Echte Pipeline der App,
/// Ollama über einen Fake-Proxy; geprüft wird die echte Logzeile beider Wege (Neu verarbeiten und Fassung im Hintergrund).
/// </summary>
public sealed class FolgeReprocessLogTest : IAsyncDisposable
{
    private const string LlmOrigin = "http://llm.invalid";
    private const string Roh = "also ähm geheimes diktat";

    private readonly FakeServer _proxy = new();
    private readonly WhisperLoomSettings _settings = new() { Engine = "online", Language = "de" };
    private readonly AppPipeline _pipeline;
    private string _doneReason = "length";
    private int _chats;

    public FolgeReprocessLogTest()
    {
        _proxy.Map(LlmOrigin + "/api/chat", _ =>
        {
            Interlocked.Increment(ref _chats);
            var body = new JsonObject
            {
                ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = "Also geheimes Dik" },
                ["done"] = true,
                ["done_reason"] = _doneReason,
            };
            return new FakeResponse(200, body.ToJsonString());
        });
        _settings.Llm.ProviderId = "ollama";
        _settings.Llm.BaseUrl = LlmOrigin;
        _settings.Llm.Model = "gemma4:e2b";
        _settings.Refine.Stage = "polish";
        SettingsStore.SetDesktop(_settings, new DesktopSettings { ProxyMode = "manual", ProxyUrl = _proxy.Base });
        _pipeline = new AppPipeline(() => _settings, new MemorySecretStore(), new ModelCache());
    }

    public async ValueTask DisposeAsync()
    {
        _pipeline.Dispose();
        await _proxy.DisposeAsync();
    }

    private static async Task<HistoryEntry> AddAsync(ControllerFixture f)
    {
        var e = new HistoryEntry(FileHistoryStore.NewId(f.Now), f.Now, "de", 2000, Roh, Roh, new Refinement(RefineMode.Off), "x", "m");
        await f.History.AddAsync(e, CancellationToken.None);
        return e;
    }

    private static string[] Lines(ControllerFixture f, string needle) =>
        [.. f.LogText.Split('\n').Where(l => l.Contains(needle, StringComparison.Ordinal))];

    private static void AssertOnlyMetadata(ControllerFixture f)
    {
        Assert.DoesNotContain("geheim", f.LogText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Dik", f.LogText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NeuVerarbeitenMitAbgeschnittenerAntwortLoggtGenauEinmalDieFehlerklasse()
    {
        using var f = new ControllerFixture(_settings, pipeline: _pipeline);
        var e = await AddAsync(f);

        Assert.Equal("skipped", await f.Controller.ReprocessAsync("polish", e.Id));

        Assert.Equal(1, _chats);
        var line = Assert.Single(Lines(f, " reprocess "));
        Assert.Contains(" refineErrorClass=RefineTruncatedException", line, StringComparison.Ordinal);
        Assert.Contains(" refineSkipped=True", line, StringComparison.Ordinal);
        Assert.Single(Lines(f, "RefineTruncated"));
        AssertOnlyMetadata(f);
    }

    [Fact]
    public async Task FassungImHintergrundMitAbgeschnittenerAntwortLoggtGenauEinmalDieFehlerklasse()
    {
        using var f = new ControllerFixture(_settings, pipeline: _pipeline);
        var e = await AddAsync(f);

        Assert.Equal("skipped", (await f.Controller.ReprocessVersionAsync(e.Id, "polish")).Code);

        Assert.Equal(1, _chats);
        var line = Assert.Single(Lines(f, " reprocess "));
        Assert.Contains(" status=skipped ", line, StringComparison.Ordinal);
        Assert.Contains(" refineErrorClass=RefineTruncatedException", line, StringComparison.Ordinal);
        Assert.Single(Lines(f, "RefineTruncated"));
        AssertOnlyMetadata(f);
    }

    [Fact]
    public async Task VollstaendigeAntwortLoggtBeimNeuVerarbeitenKeineFehlerklasse()
    {
        _doneReason = "stop";
        using var f = new ControllerFixture(_settings, pipeline: _pipeline);
        var e = await AddAsync(f);

        Assert.Equal("done", await f.Controller.ReprocessAsync("polish", e.Id));
        Assert.Equal("saved", (await f.Controller.ReprocessVersionAsync(e.Id, "beautify")).Code);

        Assert.Empty(Lines(f, "RefineTruncated"));
        var lines = Lines(f, " reprocess ");
        Assert.Equal(2, lines.Length);
        Assert.All(lines, l => Assert.Contains(" refineErrorClass=- ", l, StringComparison.Ordinal));
        AssertOnlyMetadata(f);
    }
}
