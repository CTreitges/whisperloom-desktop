using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Tests.Support;

namespace WhisperLoom.Core.Tests.Pipeline;

/// <summary>
/// Gemeinsamer Aufbau der <c>CustomModes…</c>-Tests: echte Pipeline mit echten Text-Bausteinen gegen den lokalen
/// Fake-Server; Erkennung liefert <see cref="Spoken"/>, der Chat-Endpunkt zeichnet jede Anfrage auf.
/// </summary>
public sealed class CustomModesFake : IAsyncDisposable
{
    public PipelineHarness H { get; } = new() { RealText = true };

    public ConcurrentQueue<JsonObject> Chats { get; } = new();

    public string Spoken { get; set; } = "also äh das Angebot kommt morgen";

    public Func<string> Answer { get; set; } = () => "Fertiger Text.";

    public CustomModesFake()
    {
        H.Server.Map("/v1/audio/transcriptions", _ => new FakeResponse(200, new JsonObject { ["text"] = Spoken }.ToJsonString()));
        H.Server.Map("/v1/chat/completions", r =>
        {
            Chats.Enqueue(JsonNode.Parse(r.Text)!.AsObject());
            var body = new JsonObject
            {
                ["choices"] = new JsonArray(new JsonObject
                {
                    ["message"] = new JsonObject { ["content"] = Answer() },
                    ["finish_reason"] = "stop",
                }),
            };
            return new FakeResponse(200, body.ToJsonString());
        });
        H.UseLocalServer();
        H.OwnAccess();
        H.Secrets.Set(SecretNames.Stt, Keys.K1);
        H.Secrets.Set(SecretNames.Llm, Keys.K2);
        H.Settings.Llm.Model = "access-model";
    }

    public JsonObject Last => Chats.Last();

    public static string System(JsonObject chat) => Boundary.Strip((string)chat["messages"]![0]!["content"]!);

    public static string User(JsonObject chat) => Boundary.Strip((string)chat["messages"]![1]!["content"]!);

    public static string Model(JsonObject chat) => (string)chat["model"]!;

    /// <summary>Eigener Modus anlegen, aktiv setzen und freischalten.</summary>
    public CustomMode Activate(string id, string instruction, string model = "", bool unlocked = true)
    {
        var mode = new CustomMode { Id = id, Name = id, Instruction = instruction, Model = model };
        H.Settings.Refine.CustomModes.Add(mode);
        H.Settings.Refine.CustomActive = id;
        H.Settings.Refine.PromptEnabled = unlocked;
        return mode;
    }

    public Task<DictationResult> DictateAsync() => H.TranscribeAsync();

    public ValueTask DisposeAsync() => H.DisposeAsync();
}
