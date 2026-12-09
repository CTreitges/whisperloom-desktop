using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Pipeline;
using WhisperLoom.Core.Prompts;
using WhisperLoom.Core.Tests.Support;

namespace WhisperLoom.App.Tests.ReviewFix;

/// <summary>
/// WD-FIXES Runde 3, Prüfer review-4 (Rückschritt gegenüber 9499ee4): Gibt das Modell seine Antwort in einem Marker-Tag
/// MIT Zufallsteil zurück (<c>&lt;diktat-k3f9q…&gt;…&lt;/diktat-k3f9q…&gt;</c>), entfernt die Ausgabe-Bereinigung ihn
/// wie den Tag ohne Zufallsteil. Fehlerklasse: jeder Bereinigungsweg (eingebaute Modi, „Prompt“, „Nach Anweisung“, eigene
/// Modi; online und lokal über <see cref="TextRefiner"/>) und jeder Marker-Name, den die Vorlage des Wegs nennt. Der
/// Fake antwortet mit dem echten Zufallsteil der Anfrage.
/// </summary>
public sealed partial class ReviewFixOutputMarkerTest : IAsyncDisposable
{
    private const string Raw = "also das ist ein kleiner test mit ein paar wörtern";
    private const string Body = "Also, das ist ein kleiner Test mit ein paar Wörtern.";

    private readonly FakeServer _server = new();
    private readonly HttpClient _http = Http.CreateClient();
    private string _tag = "diktat";

    public ReviewFixOutputMarkerTest()
    {
        _server.Map("/v1/chat/completions", r =>
        {
            var body = new JsonObject { ["choices"] = new JsonArray(new JsonObject { ["message"] = new JsonObject { ["content"] = Answer(r) } }) };
            return new FakeResponse(200, body.ToJsonString());
        });
        _server.Map("/api/chat", r =>
        {
            var body = new JsonObject
            {
                ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = Answer(r) },
                ["done"] = true,
                ["done_reason"] = "stop",
            };
            return new FakeResponse(200, body.ToJsonString());
        });
    }

    public async ValueTask DisposeAsync()
    {
        _http.Dispose();
        await _server.DisposeAsync();
    }

    [GeneratedRegex("-([a-z0-9]{10,})>")]
    private static partial Regex SuffixOf();

    /// <summary>Die Antwort im Tag des Wegs mit dem Zufallsteil der Anfrage (ohne V5: ein fester, damit der Weg derselbe bleibt).</summary>
    private string Answer(FakeRequest request)
    {
        var user = JsonNode.Parse(request.Text)!["messages"]![1]!["content"]!.GetValue<string>();
        var match = SuffixOf().Match(user);
        var boundary = match.Success ? match.Groups[1].Value : "k3f9qx7m2p4z";
        return $"<{_tag}-{boundary}>\n{Body}\n</{_tag}-{boundary}>";
    }

    /// <summary>Weg × Marker-Name aus der Vorlage des Wegs × online/lokal.</summary>
    public static TheoryData<string, string, bool> Cases()
    {
        var data = new TheoryData<string, string, bool>();
        foreach (var local in new[] { false, true })
        {
            foreach (var way in new[] { "polish", "readable", "beautify", "summarize", "prompt" })
            {
                data.Add(way, "diktat", local);
                data.Add(way, "dictation", local);
            }
            data.Add("instruct", "anweisung", local);
            foreach (var tag in new[] { "diktat", "auftrag", "dictation", "task" })
            {
                data.Add("custom", tag, local);
            }
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task V5_output_cleanup_removes_markers_with_the_boundary(string way, string tag, bool local)
    {
        _tag = tag;
        var language = tag is "dictation" or "task" ? "en" : "de";

        var text = await Refiner(local).RefineAsync(Raw, language, ModeOf(way), TestContext.Current.CancellationToken);

        Assert.Equal(Body, text);
    }

    private TextRefiner Refiner(bool local)
    {
        var stt = AccessResolver.ResolveStt("groq", "", "test-key-not-real-1", "");
        var access = local
            ? AccessResolver.ResolveLlm(stt, "ollama", _server.Base, "", "gemma4:e2b")
            : AccessResolver.ResolveLlm(stt, "openai", _server.Url("/v1"), "test-key-not-real-2", "gpt-4o-mini");
        return new TextRefiner(access, _http, new RefinePrompt(), TextCleanup.For(CoreText.Polisher));
    }

    private static Refinement ModeOf(string way) => way switch
    {
        "instruct" => new Refinement(RefineMode.Instruct),
        "custom" => Refinement.ForCustom(new CustomMode { Id = "kurz", Name = "Kurz", Instruction = "Mach es kurz." }),
        _ => new Refinement(RefineModes.FromKey(way)),
    };
}
