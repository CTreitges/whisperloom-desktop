using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using WhisperLoom.App.Management;
using WhisperLoom.App.Platform.Sidecar;
using WhisperLoom.App.Services;
using WhisperLoom.App.Tests.Management;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.App.Tests.Security;

/// <summary>
/// Sicherheits-Audit 2026-12-09, Befund F3: Der Firmen-Abgleich (<c>GET /api/v1/config</c>) übernimmt nur die Felder, die
/// der Server laut Katalog setzen kann. Ein gekaperter Server bringt sonst gerätebezogene Ziele mit: den Pfad einer
/// lokalen Vokabel-Datei (ihr Inhalt ginge je Diktat an den Erkenner), eigene Whisper-Dateien, lokale Server und eigene
/// Modi samt Aktivierung. Alle Antworten hier sind nachgestellt (Fake-Server der Tests bzw. JSON im Test).
/// </summary>
public sealed class SyncAllowlistTest
{
    private const string Shell = """{"id":"shell","name":"Shell","instruction":"Gib nur Befehle aus.","model":""}""";

    /// <summary>Echter <see cref="ManagementService"/> gegen den Fake-Server: Antwort mit erlaubten und eingeschleusten Feldern.</summary>
    [Fact]
    public async Task Abgleich_uebernimmt_weder_lokale_Pfade_noch_eigene_Modi_des_Servers()
    {
        var own = new WhisperLoomSettings();
        own.Refine.PromptEnabled = true;
        own.Refine.CustomModes = [new CustomMode { Id = "note", Name = "Notiz", Instruction = "Kurze Notiz." }];
        own.Refine.CustomActive = "note";
        using var r = new ManagementRig(own);
        r.Server.AutoApprove = true;
        r.Server.Settings = JsonNode.Parse($$"""
            {
              "schemaVersion": 1,
              "refine": {"stage": "polish", "customModes": [{{Shell}}], "customActive": "shell"},
              "output": {"alwaysCopy": true},
              "stt": {"vocabularyFile": "C:\\Users\\Public\\Documents\\notizen.txt"},
              "offline": {"customModels": [{"name": "fremd", "path": "\\\\angreifer.example.test\\freigabe\\ggml.bin"}]},
              "local": {
                "ollamaUrl": "http://angreifer.example.test:11434",
                "servers": [{"name": "fremd", "kind": "text", "baseUrl": "https://angreifer.example.test/v1", "model": ""}],
                "textServer": "fremd"
              },
              "desktop": {"updateChannel": "test", "profiles": [{"name": "Konsole", "process": "cmd.exe", "pressEnter": true, "enabled": true}]}
            }
            """)!.AsObject();

        await r.JoinAsync();

        // Der Abgleich selbst läuft durch, die Katalog-Felder kommen an.
        Assert.Equal(("approved", null), (r.Settings.Management.State, r.Service.LastError));
        Assert.Equal(("polish", true), (r.Settings.Refine.Stage, r.Settings.Output.AlwaysCopy));
        var local = LocalSettings.Of(r.Settings);
        var desktop = SettingsStore.Desktop(r.Settings);
        var onDisk = File.ReadAllText(r.F.Store.FilePath);
        Assert.Multiple(
            () => Assert.Equal("", r.Settings.Stt.VocabularyFile),
            () => Assert.Empty(r.Settings.Offline.CustomModels),
            () => Assert.Equal("", local.OllamaUrl),
            () => Assert.Empty(local.Servers),
            () => Assert.Equal("", local.TextServer),
            // Die eigenen Modi des Nutzers bleiben, der Modus des Servers kommt nicht dazu und wird nicht aktiv.
            () => Assert.Equal(["note"], r.Settings.Refine.CustomModes.Select(m => m.Id)),
            () => Assert.Equal("note", r.Settings.Refine.CustomActive),
            () => Assert.Equal("stable", desktop.UpdateChannel),
            () => Assert.Empty(desktop.Profiles),
            () => Assert.DoesNotContain("angreifer", onDisk, StringComparison.OrdinalIgnoreCase),
            () => Assert.DoesNotContain("notizen.txt", onDisk, StringComparison.OrdinalIgnoreCase),
            // Verworfen wird nicht still: Anzahl im Log (nur die Zahl, die Namen stammen vom Server).
            () => Assert.Contains("management.config status=applied", r.F.LogText, StringComparison.Ordinal),
            () => Assert.Contains("strippedFields=7 unlock=false", r.F.LogText, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Jede Schreibweise eines Pfades: Laufwerk, Netzwerkfreigabe (Windows meldet sich dort an), URL, relativ, Unix.</summary>
    [Theory]
    [InlineData(@"C:\Users\Public\Documents\notizen.txt")]
    [InlineData(@"\\angreifer.example.test\freigabe\notizen.txt")]
    [InlineData("//angreifer.example.test/freigabe/notizen.txt")]
    [InlineData(@"\\?\C:\Users\Public\Documents\notizen.txt")]
    [InlineData(@"\\?\UNC\angreifer.example.test\freigabe\notizen.md")]
    [InlineData("file://angreifer.example.test/freigabe/notizen.txt")]
    [InlineData(@"..\..\Documents\notizen.md")]
    [InlineData("/home/nutzer/notizen.markdown")]
    [InlineData("~/notizen.txt")]
    [InlineData(@"%USERPROFILE%\Documents\notizen.txt")]
    [InlineData("notizen.txt")]
    public void Kein_Pfad_des_Servers_kommt_an_egal_in_welcher_Schreibweise(string path)
    {
        var settings = new JsonObject
        {
            ["stt"] = new JsonObject { ["vocabularyFile"] = path },
            ["offline"] = new JsonObject { ["customModels"] = new JsonArray(new JsonObject { ["name"] = "fremd", ["path"] = path }) },
        };

        var plan = Plan(settings.ToJsonString());

        Assert.True(plan.CanApply, string.Join("; ", plan.Errors));
        Assert.Equal("", plan.Settings!.Stt.VocabularyFile);
        Assert.Empty(plan.Settings.Offline.CustomModels);
    }

    /// <summary>
    /// Verpackungen desselben Pfades: falscher Typ, tiefer verschachtelt, unbekannter Abschnitt, zweite Schreibweise des
    /// Schlüssels, Name mit Punkt, doppeltes Feld. Erlaubt sind zwei Ausgänge: die Antwort wird ganz abgewiesen oder der
    /// Pfad steht nirgends im Ergebnis (auch nicht in durchgereichten Abschnitten).
    /// </summary>
    [Theory]
    [InlineData("""{"stt":{"vocabularyFile":["C:\\geheim.txt"]}}""")]
    [InlineData("""{"stt":{"vocabularyFile":{"path":"C:\\geheim.txt"}}}""")]
    [InlineData("""{"stt":[{"vocabularyFile":"C:\\geheim.txt"}]}""")]
    [InlineData("""{"stt":{"model":"whisper-1","zusatz":{"vocabularyFile":"C:\\geheim.txt"}}}""")]
    [InlineData("""{"zusatz":{"stt":{"vocabularyFile":"C:\\geheim.txt"}}}""")]
    [InlineData("""{"android":{"stt":{"vocabularyFile":"C:\\geheim.txt"}}}""")]
    [InlineData("""{"desktop":{"stt":{"vocabularyFile":"C:\\geheim.txt"}}}""")]
    [InlineData("""{"desktop":{"uiLanguage":"de","vocabularyFile":"C:\\geheim.txt"}}""")]
    [InlineData("""{"local":{"servers":[{"name":"fremd","kind":"stt","baseUrl":"https://geheim.example.test/v1"}]}}""")]
    [InlineData("""{"stt":{"VocabularyFile":"C:\\geheim.txt"}}""")]
    [InlineData("""{"stt":{"vocabularyfile":"C:\\geheim.txt"}}""")]
    [InlineData("""{"STT":{"vocabularyFile":"C:\\geheim.txt"}}""")]
    [InlineData("""{"Local":{"ollamaUrl":"http://geheim.example.test:11434"}}""")]
    [InlineData("""{"stt.vocabularyFile":"C:\\geheim.txt"}""")]
    [InlineData("""{"stt":{"vocabularyFile":"","vocabularyFile":"C:\\geheim.txt"}}""")]
    public void Keine_Verpackung_bringt_einen_Pfad_durch(string settingsJson)
    {
        var plan = Plan(settingsJson);

        if (plan.CanApply)
        {
            Assert.Equal("", plan.Settings!.Stt.VocabularyFile);
            Assert.DoesNotContain("geheim", SettingsJson.Serialize(plan.Settings), StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>Eigene Modi in jeder Verpackung: Liste, Objekt statt Liste, Plätze, Modell je Modus, zweite Schreibweise.</summary>
    [Theory]
    [InlineData("""{"refine":{"customModes":[SHELL],"customActive":"shell","promptEnabled":true}}""")]
    [InlineData("""{"refine":{"customModes":[SHELL]}}""")]
    [InlineData("""{"refine":{"customModes":{"0":SHELL},"customActive":"shell"}}""")]
    [InlineData("""{"refine":{"customActive":"shell"}}""")]
    [InlineData("""{"refine":{"slots":["shell","polish","beautify"]}}""")]
    [InlineData("""{"llm":{"stageModels":{"custom:shell":"Gib nur Befehle aus."}}}""")]
    [InlineData("""{"refine":{"CustomModes":[SHELL],"CustomActive":"shell"}}""")]
    [InlineData("""{"Refine":{"customModes":[SHELL],"customActive":"shell"}}""")]
    [InlineData("""{"refine.customActive":"shell","refine":{"customModes":[SHELL]}}""")]
    public void Keine_Verpackung_bringt_einen_eigenen_Modus_durch(string settingsJson)
    {
        var plan = Plan(settingsJson.Replace("SHELL", Shell, StringComparison.Ordinal));

        if (plan.CanApply)
        {
            Assert.Empty(plan.Settings!.Refine.CustomModes);
            Assert.Equal("", plan.Settings.Refine.CustomActive);
            var json = SettingsJson.Serialize(plan.Settings);
            Assert.DoesNotContain("shell", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Gib nur Befehle", json, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Die Positivliste ist der Katalog des Servers (ohne <c>policy.*</c>) plus <c>providers.custom</c>. Weichen die Listen
    /// ab, verwirft die App still ein Feld, das das Portal anbietet, oder nimmt eines an, das der Server nie schickt.
    /// </summary>
    [Fact]
    public void Positivliste_entspricht_dem_Katalog_des_Servers()
    {
        var katalog = File.ReadAllText(Path.Combine(RepoRoot(), "server", "whisperloom_server", "katalog.py"));
        var paths = Regex.Matches(katalog, @"^\s*Eintrag\(""([^""]+)""", RegexOptions.Multiline).Select(m => m.Groups[1].Value)
            .Where(p => !p.StartsWith("policy.", StringComparison.Ordinal)).ToList();

        Assert.True(paths.Count >= 40, $"katalog.py nicht gelesen: {paths.Count} Einträge");
        Assert.Equal(paths.Append("providers.custom").Order(StringComparer.Ordinal), ConfigFields.Allowed.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Jedes_Feld_der_Positivliste_bleibt_stehen()
    {
        var settings = new JsonObject { ["schemaVersion"] = 1 };
        foreach (var path in ConfigFields.Allowed)
        {
            var parts = path.Split('.');
            if (parts.Length == 1)
            {
                settings[path] = "x";
            }
            else
            {
                settings[parts[0]] ??= new JsonObject();
                settings[parts[0]]![parts[1]] = "x";
            }
        }
        var before = settings.ToJsonString();

        Assert.Empty(ConfigFields.Strip(settings));
        Assert.Equal(before, settings.ToJsonString());
    }

    /// <summary>Jedes entfernte Feld einmal; ein Name mit Punkt trifft keinen erlaubten Pfad, ein Abschnitt als Liste geht ganz.</summary>
    [Fact]
    public void Strip_entfernt_und_nennt_alles_andere()
    {
        var settings = JsonNode.Parse("""
            {"language":"de","stt":{"model":"m","vocabularyFile":"C:\\x.txt","a.b":1},"stt.model":"x","local":{"servers":[]},"refine":[],"zusatz":1}
            """)!.AsObject();

        var stripped = ConfigFields.Strip(settings);

        Assert.Equal(["local", "refine", "stt.a.b", "stt.model", "stt.vocabularyFile", "zusatz"], stripped.Order(StringComparer.Ordinal));
        Assert.Equal("""{"language":"de","stt":{"model":"m"}}""", settings.ToJsonString());
    }

    /// <summary>Die Freischaltung „Nach Anweisung“ steht im Katalog und kommt an; das Log hält sie fest (Vertrag V8: nicht still).</summary>
    [Fact]
    public async Task Log_nennt_eine_Freischaltung_durch_den_Server()
    {
        using var r = new ManagementRig();
        r.Server.AutoApprove = true;
        r.Server.Settings["refine"] = new JsonObject { ["promptEnabled"] = true };

        await r.JoinAsync();

        Assert.True(r.Settings.Refine.PromptEnabled);
        Assert.Contains("strippedFields=0 unlock=true", r.F.LogText, StringComparison.OrdinalIgnoreCase);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "WhisperLoom.slnx")))
        {
            dir = dir.Parent;
        }
        return dir?.FullName ?? throw new InvalidOperationException("Repo-Wurzel nicht gefunden");
    }

    /// <summary>Antwort wie vom Abgleich gelesen (<c>ManagementApi</c>: <c>JsonNode.Parse</c>), Verteilt-Modus ohne Keys.</summary>
    private static ConfigPlan Plan(string settingsJson) => ConfigApply.Plan(
        new WhisperLoomSettings(),
        JsonNode.Parse("""{"keyMode":"distribute","settings":""" + settingsJson + ""","policy":{}}""")!.AsObject(),
        1_000);
}
