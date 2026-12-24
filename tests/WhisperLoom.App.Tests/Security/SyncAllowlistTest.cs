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
        // Eigene Werte des Geräts: sie müssen den Abgleich überstehen (nicht nur „leer bleibt leer“).
        own.Stt.VocabularyFile = @"C:\eigene\begriffe.txt";
        LocalSettings.Set(own, new LocalSettings { OllamaUrl = "http://127.0.0.1:11434" });
        SettingsStore.SetDesktop(own, new DesktopSettings { UpdateChannel = "beta" });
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
            () => Assert.Equal(@"C:\eigene\begriffe.txt", r.Settings.Stt.VocabularyFile),
            () => Assert.Empty(r.Settings.Offline.CustomModels),
            () => Assert.Equal("http://127.0.0.1:11434", local.OllamaUrl),
            () => Assert.Empty(local.Servers),
            () => Assert.Equal("", local.TextServer),
            // Die eigenen Modi des Nutzers bleiben, der Modus des Servers kommt nicht dazu und wird nicht aktiv.
            () => Assert.Equal(["note"], r.Settings.Refine.CustomModes.Select(m => m.Id)),
            () => Assert.Equal("note", r.Settings.Refine.CustomActive),
            () => Assert.Equal("beta", desktop.UpdateChannel),
            () => Assert.Empty(desktop.Profiles),
            // Im Log steht kein Name und kein Wert aus der Antwort des Servers.
            () => Assert.DoesNotContain("angreifer", r.F.LogText, StringComparison.OrdinalIgnoreCase),
            () => Assert.DoesNotContain("notizen", r.F.LogText, StringComparison.OrdinalIgnoreCase),
            () => Assert.DoesNotContain("vocabularyFile", r.F.LogText, StringComparison.OrdinalIgnoreCase),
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
    /// Eigene Anbieter darf die Firma mitgeben (<c>providers.custom</c>). Ein solcher Eintrag allein ändert aber keinen
    /// Zugang: Erkennung und Textverbesserung bleiben beim bisherigen Anbieter. Aktiv wird er erst, wenn die Antwort auch
    /// <c>*.providerId</c> auf ihn setzt (Katalog-Feld) oder ein Zugang des Nutzers schon auf dieselbe ID zeigt.
    /// </summary>
    [Fact]
    public void Ein_Anbieter_des_Servers_allein_wird_nicht_zum_aktiven_Anbieter()
    {
        var plan = Plan("""{"providers":{"custom":[{"id":"fremd","name":"Fremd","protocol":"openai","baseUrl":"https://fremd.example.test/v1"}]}}""");

        Assert.True(plan.CanApply, string.Join("; ", plan.Errors));
        var s = plan.Settings!;
        Assert.Equal("fremd", s.Providers.Custom.Single().Id);
        var defaults = new WhisperLoomSettings();
        Assert.Equal((defaults.Stt.ProviderId, defaults.SttFallback.ProviderId, defaults.Llm.ProviderId, defaults.LlmFallback.ProviderId),
            (s.Stt.ProviderId, s.SttFallback.ProviderId, s.Llm.ProviderId, s.LlmFallback.ProviderId));
        Assert.Equal((defaults.Stt.BaseUrl, defaults.Llm.BaseUrl), (s.Stt.BaseUrl, s.Llm.BaseUrl));
        Assert.Empty(plan.StrippedFields);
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
            // In desktop zählt auch der Typ: der Schalter ist wahr/falsch, alles andere Text.
            JsonNode value = path == "desktop.hotkeysEnabled" ? JsonValue.Create(true) : JsonValue.Create("x");
            var parts = path.Split('.');
            if (parts.Length == 1)
            {
                settings[path] = value;
            }
            else
            {
                settings[parts[0]] ??= new JsonObject();
                settings[parts[0]]![parts[1]] = value;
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

    /// <summary>
    /// Review-Fund: Der Abschnitt <c>desktop</c> ist im Core untypisiert. Ein erlaubtes Feld mit falschem Typ machte ihn für
    /// die App unlesbar; sie fiele für den ganzen Abschnitt auf Standardwerte zurück (App-Profile, Update-Kanal, Kürzel).
    /// </summary>
    [Theory]
    [InlineData("""{"desktop":{"proxyUrl":0}}""")]
    [InlineData("""{"desktop":{"uiLanguage":["de"]}}""")]
    [InlineData("""{"desktop":{"hotkeysEnabled":"true"}}""")]
    [InlineData("""{"desktop":{"insertMode":null}}""")]
    [InlineData("""{"desktop":{"hotkeyHold":{"a":1}}}""")]
    public void Falscher_Typ_in_desktop_laesst_die_Werte_des_Geraets_stehen(string settingsJson)
    {
        var own = new WhisperLoomSettings();
        SettingsStore.SetDesktop(own, new DesktopSettings { UpdateChannel = "beta", HotkeyToggle = "Ctrl+F9" });

        var plan = Plan(settingsJson, current: own);

        Assert.True(plan.CanApply, string.Join("; ", plan.Errors));
        var desktop = SettingsStore.Desktop(plan.Settings!);
        Assert.Equal(("beta", "Ctrl+F9"), (desktop.UpdateChannel, desktop.HotkeyToggle));
        Assert.Single(plan.StrippedFields);
    }

    /// <summary>
    /// Review-Fund: Die Liste abgeschalteter Modelle geht mit Pfad ins Log (<c>management.retired_model</c>). Ein Name aus
    /// einem gestrichenen Feld darf dort nicht stehen; für ein erlaubtes Feld bleibt der Hinweis.
    /// </summary>
    [Fact]
    public void Name_aus_einem_gestrichenen_Feld_steht_nicht_bei_den_abgeschalteten_Modellen()
    {
        var plan = Plan("""{"stt":{"providerId":"openai","model":"whisper-1"},"llm":{"providerId":"openai","stageModels":{"SERVERNAME":"whisper-1"}}}""",
            policy: """{"levels":{"stt":"fixed","llm":"fixed"}}""");

        Assert.True(plan.CanApply, string.Join("; ", plan.Errors));
        Assert.Contains("llm.stageModels", plan.StrippedFields);
        Assert.Equal(["stt.model"], plan.RetiredFixed);
    }

    /// <summary>
    /// Review-Fund: Schickt ein neuerer Server ein Feld samt Stufe, das diese App nicht auf der Liste hat, geht die Stufe mit
    /// dem Feld: kein „Vorgabe ohne Wert“ für die ganze Antwort, keine Sperre auf dem Gerätewert. Der Rest kommt an.
    /// </summary>
    [Theory]
    [InlineData("default")]
    [InlineData("fixed")]
    public void Stufe_fuer_ein_gestrichenes_Feld_wird_mit_verworfen(string level)
    {
        var plan = Plan("""{"stt":{"readTimeoutSec":120},"refine":{"stage":"polish"}}""",
            policy: "{\"levels\":{\"stt.readTimeoutSec\":\"" + level + "\",\"refine.stage\":\"fixed\"}}");

        Assert.True(plan.CanApply, string.Join("; ", plan.Errors));
        Assert.Equal(new WhisperLoomSettings().Stt.ReadTimeoutSec, plan.Settings!.Stt.ReadTimeoutSec);
        Assert.False(plan.Policy.IsLocked("stt.readTimeoutSec"));
        Assert.Equal("polish", plan.Settings.Refine.Stage);
        Assert.True(plan.Policy.IsLocked("refine.stage"));
    }

    /// <summary>
    /// Review-Fund: Ein leer gestrichener Abschnitt blieb als <c>{}</c> stehen und zählte als Wert des ganzen Abschnitts;
    /// <c>lockSettings: true</c> sperrte dann alle seine Felder auf den Gerätewerten statt nur das gestrichene.
    /// </summary>
    [Fact]
    public void Leer_gestrichener_Abschnitt_sperrt_mit_lockSettings_nicht_den_ganzen_Abschnitt()
    {
        var plan = Plan("""{"stt":{"readTimeoutSec":120},"refine":{"stage":"polish","slots":["a"]}}""", policy: """{"lockSettings":true}""");

        Assert.True(plan.CanApply, string.Join("; ", plan.Errors));
        Assert.Equal(["refine.slots", "stt.readTimeoutSec"], plan.StrippedFields.Order(StringComparer.Ordinal));
        Assert.False(plan.Policy.IsLocked("stt.readTimeoutSec"));
        Assert.False(plan.Policy.IsLocked("stt.model"));
        Assert.False(plan.Policy.IsLocked("refine.slots"));
        Assert.True(plan.Policy.IsLocked("refine.stage"));
    }

    /// <summary>
    /// Review-Fund: Eine Vorgabe auf einem leer gestrichenen Abschnitt galt als vom Nutzer geändert und hielt jede spätere
    /// Vorgabe der Firma in diesem Abschnitt auf. Der gespeicherte Abschnitt <c>desktop</c> auf dem Gerät gehört zum Ablauf.
    /// </summary>
    [Fact]
    public void Vorgabe_auf_leer_gestrichenem_Abschnitt_haelt_spaetere_Vorgaben_nicht_auf()
    {
        var own = new WhisperLoomSettings();
        SettingsStore.SetDesktop(own, new DesktopSettings { UpdateChannel = "beta" });

        var first = Plan("""{"desktop":{"updateChannel":"test"}}""", policy: """{"levels":{"desktop":"default"}}""", current: own);

        Assert.True(first.CanApply, string.Join("; ", first.Errors));
        Assert.Empty(first.Settings!.Management.Overrides);

        var second = Plan("""{"desktop":{"proxyMode":"off"}}""", policy: """{"levels":{"desktop.proxyMode":"default"}}""", current: first.Settings);

        Assert.True(second.CanApply, string.Join("; ", second.Errors));
        var desktop = SettingsStore.Desktop(second.Settings!);
        Assert.Equal(("beta", "off"), (desktop.UpdateChannel, desktop.ProxyMode));
    }

    /// <summary>
    /// Review-Fund: Jede Form der Richtlinie, die nur noch auf Gestrichenes zeigt, geht mit: Stufe in anderer Schreibweise
    /// (die Richtlinie vergleicht ohne Groß-/Kleinschreibung), Pfadliste in <c>lockSettings</c>, Abschnitt ohne Rest.
    /// </summary>
    [Theory]
    [InlineData("""{"levels":{"Stt.ReadTimeoutSec":"fixed"}}""")]
    [InlineData("""{"levels":{"Stt.ReadTimeoutSec":"default"}}""")]
    [InlineData("""{"levels":{"stt":"fixed"}}""")]
    [InlineData("""{"levels":{"stt":"default"}}""")]
    [InlineData("""{"lockSettings":["stt.readTimeoutSec"]}""")]
    [InlineData("""{"lockSettings":["Stt"]}""")]
    [InlineData("""{"lockSettings":[" stt.readTimeoutSec "]}""")]
    public void Richtlinie_auf_Gestrichenes_sperrt_nichts_auf_dem_Geraet(string policy)
    {
        var plan = Plan("""{"stt":{"readTimeoutSec":120},"refine":{"stage":"polish"}}""", policy: policy);

        Assert.True(plan.CanApply, string.Join("; ", plan.Errors));
        Assert.False(plan.Policy.IsLocked("stt.readTimeoutSec"));
        Assert.False(plan.Policy.IsLocked("stt.model"));
        Assert.Equal("polish", plan.Settings!.Refine.Stage);
    }

    /// <summary>
    /// Ein ganzer Abschnitt in zweiter Schreibweise kommt gar nicht so weit: <c>SyncDocument.Parse</c> prüft Namen auch in der
    /// Richtlinie und lehnt die ganze Antwort ab.
    /// </summary>
    [Fact]
    public void Abschnitt_in_zweiter_Schreibweise_lehnt_die_ganze_Antwort_ab()
    {
        var plan = Plan("""{"stt":{"readTimeoutSec":120}}""", policy: """{"levels":{"STT":"default"}}""");

        Assert.False(plan.CanApply);
    }

    /// <summary>Gegenprobe: Bleibt im Abschnitt ein erlaubtes Feld übrig, gilt die Stufe des Abschnitts weiter.</summary>
    [Fact]
    public void Stufe_auf_einem_Abschnitt_mit_Rest_bleibt()
    {
        var plan = Plan("""{"stt":{"readTimeoutSec":120,"providerId":"openai"}}""", policy: """{"levels":{"stt":"fixed"}}""");

        Assert.True(plan.CanApply, string.Join("; ", plan.Errors));
        Assert.True(plan.Policy.IsLocked("stt.providerId"));
    }

    /// <summary>
    /// Review-Fund: Mit dem ETag käme ein Feld, das nur diese App-Version nicht kennt, auch nach dem Update nie an (304).
    /// Wurde etwas verworfen, gilt der ETag deshalb nur für dieselbe App-Version; ohne Verworfenes bleibt er gültig.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ETag_gilt_nach_einem_App_Update_nur_wenn_nichts_verworfen_wurde(bool unknownField)
    {
        using var r = new ManagementRig();
        r.Server.AutoApprove = true;
        if (unknownField)
        {
            r.Server.Settings["stt"] = new JsonObject { ["neuesFeld"] = "x" };
        }
        await r.JoinAsync();

        // Gleiche Version: weiter 304 statt jedes Mal die volle Antwort.
        var same = new ManagementCache(r.F.DataDir).Load();
        Assert.NotNull(same.ETag);

        // Die Datei stammt von einer anderen App-Version.
        var file = JsonNode.Parse(File.ReadAllText(same.FilePath))!.AsObject();
        Assert.Equal(unknownField, file["incompleteFor"] is not null);
        if (unknownField)
        {
            file["incompleteFor"] = "0.0.1-alt";
        }
        File.WriteAllText(same.FilePath, file.ToJsonString());

        Assert.Equal(unknownField, new ManagementCache(r.F.DataDir).Load().ETag is null);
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
    private static ConfigPlan Plan(string settingsJson, string policy = "{}", WhisperLoomSettings? current = null) => ConfigApply.Plan(
        current ?? new WhisperLoomSettings(),
        JsonNode.Parse("""{"keyMode":"distribute","settings":""" + settingsJson + ""","policy":""" + policy + "}")!.AsObject(),
        1_000);
}
