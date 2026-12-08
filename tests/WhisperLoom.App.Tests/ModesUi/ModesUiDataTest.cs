using System.Text.Json.Nodes;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using WhisperLoom.App.Localization;
using WhisperLoom.App.Tests.Settings;
using WhisperLoom.App.ViewModels;
using WhisperLoom.App.ViewModels.Settings;
using WhisperLoom.App.Views;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Tests.ModesUi;

/// <summary>
/// WD-MODES-UI Daten-Erhalt (PFLICHT:daten-erhalt): Die Schreibwege der Seite „Modi“ (bearbeiten, löschen, sortieren, Platz
/// ändern, „Standard wiederherstellen“) ändern in der Einstellungsdatei genau ihren Pfad. Vorbestand: alle Felder belegt,
/// dazu unbekannte Felder oben, in <c>refine</c> und in einem eigenen Modus. Vergleich vorher = nachher bis auf die Änderung.
/// </summary>
public sealed class ModesUiDataTest
{
    private static WhisperLoomSettings Prefilled()
    {
        var s = ModesUiKit.Settings(customs: 3);
        s.Refine.Stage = "summarize";
        s.Refine.Slots = ["polish", "custom:m3", "summarize", "instruct"];
        s.Refine.CustomModes[1].Model = "gpt-test";
        s.Llm.StageModels["polish"] = "x-polish";
        s.History.Enabled = false;
        s.Stt.Vocabulary = "WhisperLoom, Avalonia";
        var json = JsonNode.Parse(SettingsJson.Serialize(s))!.AsObject();
        json["futureTop"] = new JsonObject { ["x"] = 1 };
        json["refine"]!["futureRefine"] = true;
        json["refine"]!["customModes"]![0]!["color"] = "blau";
        return SettingsJson.Deserialize(json.ToJsonString());
    }

    private static JsonObject File(ControllerFixture f) => JsonNode.Parse(System.IO.File.ReadAllText(f.Store.FilePath))!.AsObject();

    private static JsonArray Modes(JsonObject o) => o["refine"]!["customModes"]!.AsArray();

    [AvaloniaFact]
    public async Task Page_writes_keep_every_field_they_do_not_name()
    {
        Loc.Instance.SetLanguage("de");
        using var f = new ControllerFixture(Prefilled());
        f.Store.Save(f.Controller.Settings);
        var expected = File(f);
        Assert.Equal("blau", (string?)Modes(expected)[0]!["color"]);
        var window = new SettingsWindow(new SettingsViewModel(f.Controller, new MemorySecretStore(), new FakeAccessChecker())) { Width = 900, Height = 1100 };
        window.Show();
        SettingsUi.Show(window, "modes");
        var list = ModesUiKit.Named<ItemsControl>(window, "ModeList");
        Button Row(string name, string text) => list.GetVisualDescendants().OfType<Button>()
            .First(b => b.DataContext is CustomModeRow r && r.Name == name && (b.Content as string) == text);

        async Task Check(string step)
        {
            await window.Settings!.Pending;
            var actual = File(f);
            Assert.True(JsonNode.DeepEquals(expected, actual), $"{step}:\nerwartet {expected.ToJsonString()}\nist      {actual.ToJsonString()}");
        }

        // Bearbeiten: nur der Name von m1, Zusatzfeld „color“ bleibt.
        ModesUiKit.Click(window, Row("Modus 1", "Bearbeiten"));
        ModesUiKit.Type(window, ModesUiKit.Named<TextBox>(window, "NameBox"), "Mail");
        ModesUiKit.Click(window, ModesUiKit.Named<Button>(window, "ApplyModeButton"));
        Modes(expected)[0]!["name"] = "Mail";
        await Check("bearbeiten");

        // Sortieren: m2 nach oben.
        ModesUiKit.Click(window, Row("Modus 2", "↑"));
        var m2 = Modes(expected)[1]!.DeepClone();
        Modes(expected).RemoveAt(1);
        Modes(expected).Insert(0, m2);
        await Check("sortieren");

        // Löschen: m3 (liegt auf Platz 2; der Platz bleibt roh stehen und fällt beim Lesen auf den Standard).
        ModesUiKit.Click(window, Row("Modus 3", "Löschen"));
        Modes(expected).RemoveAt(2);
        await Check("loeschen");

        // Platz ändern: Platz 4 → Prompt. Gespeichert wird die wirksame Liste (Platz 2 ist ohne m3 jetzt „beautify“).
        var slots = ModesUiKit.Named<ItemsControl>(window, "SlotList").GetVisualDescendants().OfType<ComboBox>().ToList();
        slots[3].SelectedItem = slots[3].Items.OfType<Choice>().Single(c => c.Value == "prompt");
        ModesUiKit.Settle(window);
        expected["refine"]!["slots"] = new JsonArray("polish", "beautify", "summarize", "prompt");
        await Check("platz");

        // Standard wiederherstellen.
        ModesUiKit.Click(window, ModesUiKit.Named<Button>(window, "ResetSlotsButton"));
        expected["refine"]!["slots"] = new JsonArray([.. CustomModeRules.DefaultSlots.Select(s => (JsonNode)s)]);
        await Check("standard");
        Assert.True((bool)expected["refine"]!["futureRefine"]!);
        Assert.Equal(1, (int)File(f)["futureTop"]!["x"]!);
        window.Close();
    }
}
