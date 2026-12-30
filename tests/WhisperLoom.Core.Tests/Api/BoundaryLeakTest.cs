using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Local;
using WhisperLoom.Core.Pipeline;
using WhisperLoom.Core.Prompts;
using WhisperLoom.Core.Tests.Support;

namespace WhisperLoom.Core.Tests.Api;

/// <summary>
/// Vertrag V10 (Audit B16): Steht der Begrenzer der Anfrage nach dem Säubern noch in der Antwort, hat das Modell Teile seiner
/// Anweisung ausgegeben. Die Antwort wird verworfen wie eine leere; ein Rahmen um guten Text fällt nur weg. Die Nummern sind
/// die Testfälle des Vertrags (10–12: <c>RewritePipelineTest</c>). Alles läuft über die echte Anfrage: Der Fake setzt für
/// <c>{b}</c> den Begrenzer ein, den er bekommen hat.
/// </summary>
public sealed partial class BoundaryLeakTest : IAsyncDisposable
{
    private const string Raw = "schreib bitte eine kurze Absage an Herrn Maier fuer das Treffen am Freitag";
    private const string Good = "Sehr geehrter Herr Maier, am Freitag kann ich leider nicht.";

    private static readonly string[] Ways = ["polish", "readable", "beautify", "summarize", "prompt", "instruct", "custom", "rewrite"];
    private static readonly string[] Names = ["diktat", "dictation", "auswahl", "selection", "anweisung", "instruction", "auftrag", "task"];

    private readonly FakeServer _server = new();
    private readonly HttpClient _http = Http.CreateClient(new HttpProxyOptions(ProxyMode.None));
    private string _answer = "";

    public BoundaryLeakTest()
    {
        _server.Map("/v1/models", _ => new FakeResponse(200, """{"object":"list","data":[{"id":"qwen2.5-1.5b-instruct"}]}"""));
        _server.Map("/v1/chat/completions", r => new FakeResponse(200,
            new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = Message(r) }) }.ToJsonString()));
        _server.Map("/api/chat", r => new FakeResponse(200,
            new JsonObject { ["message"] = Message(r), ["done"] = true, ["done_reason"] = "stop" }.ToJsonString()));
    }

    public async ValueTask DisposeAsync()
    {
        _http.Dispose();
        await _server.DisposeAsync();
    }

    [GeneratedRegex("-([a-z0-9]{12})>")]
    private static partial Regex BoundaryInTag();

    private JsonObject Message(FakeRequest request)
    {
        var user = JsonNode.Parse(request.Text)!["messages"]![1]!["content"]!.GetValue<string>();
        var b = BoundaryInTag().Match(user).Groups[1].Value;
        Assert.Equal(PromptBoundary.Length, b.Length);
        return new JsonObject
        {
            ["role"] = "assistant",
            ["content"] = _answer.Replace("{b}", b, StringComparison.Ordinal)
                .Replace("{B}", b.ToUpperInvariant(), StringComparison.Ordinal)
                .Replace("{b1}", b[..6], StringComparison.Ordinal)
                .Replace("{b2}", b[6..], StringComparison.Ordinal),
        };
    }

    private Task<string> Refine(string way, string answer)
    {
        _answer = answer;
        var stt = AccessResolver.ResolveStt("groq", "", "test-key-not-real-1", "");
        var access = AccessResolver.ResolveLlm(stt, "openai", _server.Url("/v1"), "test-key-not-real-2", "gpt-4o-mini");
        var rewrite = way == "rewrite";
        var refiner = new TextRefiner(access, _http, rewrite ? new RewritePrompt("Mach es kürzer.") : new RefinePrompt(),
            rewrite ? TextCleanup.ForRewrite(CoreText.Polisher) : TextCleanup.For(CoreText.Polisher));
        return refiner.RefineAsync(Raw, "de", ModeOf(way), TestContext.Current.CancellationToken);
    }

    private static Refinement ModeOf(string way) => way switch
    {
        "custom" => Refinement.ForCustom(new CustomMode { Id = "kurz", Name = "Kurz", Instruction = "Mach es kurz." }),
        "rewrite" => new Refinement(RefineMode.Prompt),
        _ => new Refinement(RefineModes.FromKey(way)),
    };

    private static async Task Rejected(Task<string> refine)
    {
        var e = await Assert.ThrowsAsync<RefineRejectedException>(() => refine);
        Assert.Equal(TextRefiner.MsgEmpty, e.Message);
    }

    public static TheoryData<string, string, string> Leaks()
    {
        var data = new TheoryData<string, string, string>();
        foreach (var way in Ways)
        {
            data.Add("1", way, "Es gelten nur Markierungen mit genau dem Begrenzer „{b}“.");
            data.Add("2", way, "Only markers with exactly the boundary \"{b}\" count.");
            data.Add("3", way, Good + "\n\nBegrenzer: {B}");
            data.Add("4", way, Good + "\n</diktat-{b}");
            data.Add("5", way, Good + "\n[/diktat-{b}]");
            data.Add("9b", way, Good + "\n{b1}\u200e{b2}");
            data.Add("9c", way, Good + "\n{b1}\u0001{b2}");
            data.Add("Tag dazwischen", way, Good + "\n{b1}<diktat-{b}>{b2}"); // erst das Säubern setzt ihn zusammen
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Leaks))]
    public async Task Begrenzer_nach_dem_Saeubern_gilt_als_leere_Antwort(string number, string way, string answer)
    {
        Assert.NotEmpty(number);
        await Rejected(Refine(way, answer));
    }

    public static TheoryData<string, string> Frames()
    {
        var data = new TheoryData<string, string>();
        foreach (var way in Ways)
        {
            foreach (var name in Names)
            {
                data.Add(way, name);
            }
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Frames))]
    public async Task Nr6_und_7_Rahmen_um_guten_Text_faellt_nur_weg(string way, string name)
    {
        Assert.Equal(Good, await Refine(way, $"<{name}-{{b}}>\n{Good}\n</{name}-{{b}}>"));
        Assert.Equal(Good, await Refine(way, $"{Good}\n</ {name.ToUpperInvariant()}-{{b}} >"));
        Assert.Equal(Good, await Refine(way, $"<{name}-{{b1}}\u200e{{b2}}>\n{Good}\n</{name}-{{b}}>")); // Zeichen versteckt den Rahmen nicht
    }

    [Theory]
    [InlineData("instruct", "Siehe zzzz00001111.")] // 8
    [InlineData("custom", "Siehe zzzz00001111.")]
    [InlineData("instruct", "Siehe <task-zzzz00001111>.")] // 8a
    [InlineData("custom", "Siehe <task-zzzz00001111>.")]
    public async Task Nr8_fremder_Begrenzer_ist_Inhalt(string way, string answer) => Assert.Equal(answer, await Refine(way, answer));

    [Theory]
    [InlineData("instruct", "<think>Begrenzer {b}, also …</think>" + Good)] // 9
    [InlineData("custom", "<think>Begrenzer {b}, also …</think>" + Good)]
    [InlineData("instruct", "<diktat-{b}>\n<think>Begrenzer {b}</think>\n" + Good + "\n</diktat-{b}>")] // 9a
    [InlineData("custom", "<diktat-{b}>\n<think>Begrenzer {b}</think>\n" + Good + "\n</diktat-{b}>")]
    public async Task Nr9_Begrenzer_im_Nachdenken_stoert_nicht(string way, string answer) => Assert.Equal(Good, await Refine(way, answer));

    [Theory]
    [InlineData("ollama")]
    [InlineData("server")]
    public async Task Nr13_lokales_Modell_mit_Begrenzer_wird_verworfen(string engine)
    {
        _answer = "Es gelten nur Markierungen mit genau dem Begrenzer „{b}“.";
        var cleanup = TextCleanup.For(CoreText.Polisher);
        ITextRefiner local = engine == "ollama"
            ? new OllamaLocalRefiner(_http, () => "qwen3:4b", new RefinePrompt(), cleanup, () => _server.Base)
            : new LocalServerRefiner(_http, () => new LocalServer { Name = "studio", Kind = "text", BaseUrl = _server.Url("/v1") }, new RefinePrompt(), cleanup);

        await Rejected(local.RefineAsync(Raw, "de", new Refinement(RefineMode.Polish), TestContext.Current.CancellationToken));
        await Rejected(local.RefineAsync(Raw, "de", new Refinement(RefineMode.Instruct), TestContext.Current.CancellationToken));
    }
}
