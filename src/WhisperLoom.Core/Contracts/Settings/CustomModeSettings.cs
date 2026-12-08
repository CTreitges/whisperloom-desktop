using System.Text.Json;
using System.Text.Json.Serialization;

namespace WhisperLoom.Core.Contracts.Settings;

/// <summary>
/// Ein eigener Modus (<c>refine.customModes[]</c>, Vertrag <c>contract-slots.md</c>, Konzept §4): Name, Anweisung an das
/// Textmodell und Modell je Modus. Keine Obergrenze (Christof 02.12.). <see cref="ToString"/> nennt nur die ID — die
/// Anweisung ist Nutzertext und gehört in kein Log.
/// </summary>
public sealed class CustomMode
{
    /// <summary>a–z, 0–9, „-“, höchstens 32 Zeichen, eindeutig (<see cref="CustomModeRules.IsValidId"/>).</summary>
    public string Id { get; set; } = "";

    public string Name { get; set; } = "";

    /// <summary>Anweisung an das Textmodell; leer = Hinweis statt Aufruf.</summary>
    public string Instruction { get; set; } = "";

    /// <summary>"" = Modell der Stufe „Glätten“ (<c>llm.stageModels.polish</c>, sonst Modell des Zugangs).</summary>
    public string Model { get; set; } = "";

    /// <summary>Unbekannte Felder eines Eintrags (neuere App-Versionen) bleiben beim Zurückschreiben erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    public override string ToString() => $"CustomMode({Id})";
}

/// <summary>
/// Liest <c>refine.slots</c> nachsichtig: alles außer einer Liste aus Texten (Zahl, Text, Objekt, gemischte Liste) wird
/// null = Standard (Leseregel im Vertrag), statt die ganze Datei abzulehnen.
/// </summary>
internal sealed class SlotListConverter : JsonConverter<List<string>?>
{
    public override bool HandleNull => true;

    public override List<string>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            reader.Skip();
            return null;
        }
        var list = new List<string>();
        var valid = true;
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType == JsonTokenType.String)
            {
                list.Add(reader.GetString()!);
            }
            else
            {
                valid = false;
                reader.Skip();
            }
        }
        return valid ? list : null;
    }

    public override void Write(Utf8JsonWriter writer, List<string>? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }
        writer.WriteStartArray();
        foreach (var entry in value)
        {
            writer.WriteStringValue(entry);
        }
        writer.WriteEndArray();
    }
}
