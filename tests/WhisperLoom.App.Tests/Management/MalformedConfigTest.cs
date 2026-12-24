using System.Text.Json.Nodes;
using WhisperLoom.App.Management;
using WhisperLoom.Core.Contracts;
using static WhisperLoom.App.Tests.Management.MalformedKit;

namespace WhisperLoom.App.Tests.Management;

/// <summary>
/// WL-DUPFIELD: Eine fehlerhafte Antwort des Firmen-Servers wird nur abgelehnt: kein Absturz, nichts halb geschrieben, der
/// nächste Abgleich mit sauberer Antwort läuft durch. Echter <see cref="ManagementService"/> gegen den Fake-Server.
/// </summary>
public sealed class MalformedConfigTest
{
    /// <summary>Fehlerhafte Antworten auf <c>GET /config</c>: Name → Body aus der echten Konfiguration.</summary>
    private static readonly Dictionary<string, Func<JsonObject, string>> Bodies = new()
    {
        // Doppelte Felder, auch in einem Teil, den die App nicht liest.
        ["doppelt: settings.stt"] = c => Twice(c, "settings", "stt"),
        ["doppelt: settings"] = c => Twice(c, null, "settings"),
        ["doppelt: keyMode"] = c => Twice(c, null, "keyMode"),
        ["doppelt: policy.levels"] = c => Twice(c, "policy", "levels"),
        ["doppelt: secrets"] = c => Twice(c, "secrets", "groq"),
        ["doppelt: proxy.baseUrl"] = c => With(c, "proxy", """{"baseUrl":"https://a.example.test","baseUrl":"https://b.example.test"}"""),
        ["doppelt: unbekanntes Feld"] = c => With(c, "zusatz", """{"a":1,"a":2}"""),
        // Falscher Typ an den direkt gelesenen Stellen.
        ["proxy ist Text"] = c => With(c, "proxy", "\"x\""),
        ["proxy ist Zahl"] = c => With(c, "proxy", "5"),
        ["proxy ist Liste"] = c => With(c, "proxy", """[{"baseUrl":"https://a.example.test"}]"""),
        ["proxy.baseUrl ist Objekt"] = c => With(c, "proxy", """{"baseUrl":{}}"""),
        ["settings ist Text"] = c => With(c, "settings", "\"x\""),
        ["settings ist Liste"] = c => With(c, "settings", "[]"),
        ["policy ist Text"] = c => With(c, "policy", "\"x\""),
        ["policy ist false"] = c => With(c, "policy", "false"),
        ["secrets ist Text"] = c => With(c, "secrets", "\"x\""),
        ["secrets ist Liste"] = c => With(c, "secrets", "[]"),
        ["keyMode ist Zahl"] = c => With(c, "keyMode", "5"),
        ["keyMode ist Objekt"] = c => With(c, "keyMode", """{"mode":"distribute"}"""),
        ["tenantName ist Objekt"] = c => With(c, "tenantName", "{}"),
        ["syncIntervalSec ist Text"] = c => With(c, "syncIntervalSec", "\"900\""),
        // Pflichtteile der Konfiguration (server-api.md §3.3): ohne sie fielen alle Vorgaben und Sperren weg.
        ["settings fehlt"] = c => Without(c, "settings"),
        ["policy fehlt"] = c => Without(c, "policy"),
        ["policy ist null"] = c => With(c, "policy", "null"),
        ["policy ohne levels"] = c => With(c, "policy", """{"historyEnabled":true}"""),
        ["policy.levels ist null"] = c => With(c, "policy", """{"levels":null}"""),
        ["keyMode fehlt"] = c => Without(c, "keyMode"),
        ["keyMode ist null"] = c => With(c, "keyMode", "null"),
        ["keyMode unbekannt"] = c => With(c, "keyMode", "\"Distribute\""),
        ["secrets fehlt im Verteilt-Modus"] = c => Without(c, "secrets"),
        ["secrets ist null im Verteilt-Modus"] = c => With(c, "secrets", "null"),
        ["leeres Objekt"] = _ => "{}",
        ["Fehlerobjekt mit Status 200"] = _ => """{"error":"service_unavailable","message":"Wartung"}""",
        // Der Credential Manager nähme den zweiten Key nicht an, der erste wäre schon geschrieben.
        ["Key zu lang"] = c => With(c, "secrets", $$"""{"groq":"test-key-not-real-9","llm":"{{new string('k', 1281)}}"}"""),
        // Lesbar, aber nicht als Text bzw. im Zwischenspeicher darstellbar.
        ["halbes Unicode-Zeichen: tenantName"] = c => With(c, "tenantName", "\"\\ud800\""),
        ["halbes Unicode-Zeichen: unbekanntes Feld"] = c => With(c, "zusatz", "\"\\ud800\""),
        ["halbes Unicode-Zeichen: Feldname"] = c => With(c, "zusatz", """{"\ud800":1}"""),
        ["zu tief verschachtelt"] = c => With(c, "zusatz", string.Concat(Enumerable.Repeat("[", 63)) + new string(']', 63)),
        // Status 200 ohne lesbares JSON-Objekt.
        ["leer"] = _ => "",
        ["nur Leerraum"] = _ => " \r\n",
        ["null"] = _ => "null",
        ["Liste"] = c => "[" + c.ToJsonString() + "]",
        ["Text"] = _ => "\"ok\"",
        ["HTML"] = _ => "<!doctype html><title>Anmeldung</title>",
        ["abgeschnitten"] = c => c.ToJsonString()[..^1],
    };

    public static TheoryData<string> BodyNames => [.. Bodies.Keys];

    [Theory]
    [MemberData(nameof(BodyNames))]
    public async Task Fehlerhafte_Konfiguration_wird_abgelehnt_und_der_naechste_Abgleich_laeuft(string name)
    {
        using var r = await JoinedAsync();
        var before = State(r);
        // Neue Vorgabe und neuer Key der Firma, aber die Antwort kommt fehlerhaft an.
        r.Server.Settings["refine"] = new JsonObject { ["stage"] = "beautify" };
        r.Server.Secrets["groq"] = "test-key-not-real-9";
        r.Server.Tamper[ConfigPath] = body => Json(Bodies[name](JsonNode.Parse(body)!.AsObject()));
        r.F.Now = r.F.Now.AddMinutes(15);

        SyncOutcome? outcome = null;
        var error = await Record.ExceptionAsync(async () => outcome = await r.Service.SyncAsync(CancellationToken.None));

        Assert.Multiple(
            () => Assert.Null(error),
            () => Assert.Equal((SyncOutcome.Failed, "config_invalid"), (outcome, r.Service.LastError)),
            () => Assert.Equal(before, State(r)));
        Assert.DoesNotContain("test-key-not-real", r.F.LogText, StringComparison.Ordinal);

        r.Server.Tamper.Clear();
        Assert.Equal(SyncOutcome.Synced, await r.Service.SyncAsync(CancellationToken.None)); // kein 304 auf die abgelehnte Antwort
        Assert.Null(r.Service.LastError);
        Assert.Equal("beautify", r.Settings.Refine.Stage);
        Assert.Equal("test-key-not-real-9", r.Company.Values[SecretNames.Stt]);
        Assert.Equal(SyncOutcome.NotModified, await r.Service.SyncAsync(CancellationToken.None));
    }

    /// <summary>Ohne Proxy-Adresse verlöre der Zugang im Proxy-Modus den Eintrag „Firma“ und damit das Geräte-Token.</summary>
    [Theory]
    [InlineData(null)]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"baseUrl":null}""")]
    [InlineData("""{"baseUrl":""}""")]
    public async Task Proxy_Modus_ohne_Adresse_wird_abgelehnt(string? proxy)
    {
        using var r = await JoinedAsync("proxy");
        r.Server.Settings["refine"] = new JsonObject { ["stage"] = "beautify" };
        r.Server.Tamper[ConfigPath] = body => Json(proxy is null
            ? Without(JsonNode.Parse(body)!.AsObject(), "proxy")
            : With(JsonNode.Parse(body)!.AsObject(), "proxy", proxy));
        var before = State(r);

        Assert.Equal(SyncOutcome.Failed, await r.Service.SyncAsync(CancellationToken.None));
        Assert.Equal(before, State(r));

        r.Server.Tamper.Clear();
        Assert.Equal(SyncOutcome.Synced, await r.Service.SyncAsync(CancellationToken.None));
        Assert.Equal(Core.Api.CompanyProvider.EntryId, r.Settings.Stt.ProviderId);
    }

    /// <summary>Jede Stelle der Konfiguration einmal mit jedem anderen JSON-Typ: angewandt oder abgelehnt, nie eine Ausnahme.</summary>
    [Theory]
    [InlineData("proxy")]
    [InlineData("distribute")]
    public async Task Kein_falscher_Typ_an_irgendeiner_Stelle_wirft(string keyMode)
    {
        using var r = await JoinedAsync(keyMode);
        // proxy fehlt im Verteilt-Modus: trotzdem prüfen, der Zwischenspeicher liest es in beiden.
        var paths = Paths(r.Server.BuildConfig(), []).Append(["proxy"]).Append(["secrets"]).ToList();
        Assert.True(paths.Count > 15, "zu wenige Stellen: " + paths.Count);
        var failures = new List<string>();
        foreach (var path in paths)
        {
            foreach (var wrong in new[] { "null", "true", "5", "1e99999999999", "\"x\"", "\"\"", "[]", "[null]", "{}", """{"x":{"y":[1]}}""" })
            {
                r.Cache.ForgetETag(); // immer die volle Antwort
                r.Server.Tamper[ConfigPath] = body => Json(Replace(JsonNode.Parse(body)!.AsObject(), path, JsonNode.Parse(wrong)));
                var before = State(r);
                try
                {
                    var outcome = await r.Service.SyncAsync(CancellationToken.None);
                    if (outcome is not SyncOutcome.Synced && State(r) != before)
                    {
                        failures.Add($"{string.Join('.', path)} = {wrong}: {outcome}, aber Stand geändert");
                    }
                }
                catch (Exception e)
                {
                    failures.Add($"{string.Join('.', path)} = {wrong}: {e.GetType().Name} {e.Message}");
                }
            }
        }
        Assert.True(failures.Count == 0, string.Join('\n', failures));
        r.Server.Tamper.Clear();
        r.Cache.ForgetETag();
        Assert.Equal(SyncOutcome.Synced, await r.Service.SyncAsync(CancellationToken.None));
    }

    /// <summary>Wie beim Import einer Datei nennt das Log den Grund der Ablehnung, aber keinen Namen und keinen Wert der Antwort.</summary>
    [Theory]
    [InlineData("""{"output":{"pressEnter":true,"PressEnter":false},"note":"geheim-1"}""", "field-case-duplicate")]
    [InlineData("""{"output.pressEnter":true,"note":"geheim-1"}""", "field-dotted-name")]
    [InlineData("""{"refine":{"customModes":[null]},"note":"geheim-1"}""", "list-empty-entry")]
    [InlineData("""{"history":{"size":1e99999999999},"note":"geheim-1"}""", "number-exponent")]
    [InlineData("""{"schemaVersion":99,"note":"geheim-1"}""", "NotSupportedException")] // Nr. 104: ohne Kennung die Fehlerklasse
    public async Task Abgleich_loggt_den_Grund_der_Ablehnung_ohne_Inhalte(string settings, string reason)
    {
        using var r = await JoinedAsync();
        r.Server.Tamper[ConfigPath] = body => Json(With(JsonNode.Parse(body)!.AsObject(), "settings", settings));
        r.Cache.ForgetETag();

        Assert.Equal(SyncOutcome.Failed, await r.Service.SyncAsync(CancellationToken.None));

        var line = Assert.Single(r.F.LogText.Split('\n'), l => l.Contains(" import.rejected ", StringComparison.Ordinal));
        Assert.EndsWith($" import.rejected reason={reason} verb=sync", line, StringComparison.Ordinal);
        Assert.DoesNotContain("geheim", r.F.LogText, StringComparison.Ordinal);
        Assert.DoesNotContain("pressEnter", r.F.LogText, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Gültiges JSON, aber der Vergleich mit der eigenen Wahl des Nutzers kann die Zahl nicht lesen.</summary>
    [Fact]
    public async Task Riesiger_Exponent_in_einer_ueberschriebenen_Vorgabe_wird_abgelehnt()
    {
        using var r = await JoinedAsync();
        r.Settings.History.Size = 25;
        r.Settings.Management.Overrides = ["history.size"];
        r.Server.Settings["history"] = new JsonObject { ["size"] = 100 };
        r.Server.Levels["history.size"] = "default";
        r.Server.Tamper[ConfigPath] = body => Json(body.Replace("\"size\":100", "\"size\":1e99999999999", StringComparison.Ordinal));
        var before = State(r);

        Assert.Equal(SyncOutcome.Failed, await r.Service.SyncAsync(CancellationToken.None));
        Assert.Equal("config_invalid", r.Service.LastError);
        Assert.Equal(before, State(r));
        Assert.DoesNotContain("1e99", r.F.LogText, StringComparison.Ordinal);

        r.Server.Tamper.Clear();
        Assert.Equal(SyncOutcome.Synced, await r.Service.SyncAsync(CancellationToken.None));
        Assert.Equal(25, r.Settings.History.Size); // eigene Wahl bleibt
    }

    /// <summary>Pflichtteile nur, wo der Vertrag sie nennt: ohne <c>proxy</c>, Firmenname, Intervall und Keys gilt die Antwort.</summary>
    [Fact]
    public async Task Knappe_aber_gueltige_Konfiguration_wird_angewandt()
    {
        using var r = await JoinedAsync();
        r.Server.Settings["refine"] = new JsonObject { ["stage"] = "beautify" };
        r.Server.Secrets = [];
        r.Server.Tamper[ConfigPath] = body => Json(Without(JsonNode.Parse(Without(JsonNode.Parse(body)!.AsObject(), "tenantName"))!.AsObject(), "syncIntervalSec"));

        Assert.Equal(SyncOutcome.Synced, await r.Service.SyncAsync(CancellationToken.None));
        Assert.Equal(("beautify", "Muster GmbH"), (r.Settings.Refine.Stage, r.Settings.Management.TenantName));
        Assert.Empty(r.Company.Values);
    }

    /// <summary>Die Schleife selbst (Fehlerfang aus PR #98) läuft nach einer abgelehnten Antwort weiter.</summary>
    [Theory]
    [InlineData("doppelt: settings.stt")]
    [InlineData("proxy ist Text")]
    public async Task Fehlerhafte_Konfiguration_beendet_die_Abgleich_Schleife_nicht(string name)
    {
        using var r = await JoinedAsync();
        r.Server.Settings["refine"] = new JsonObject { ["stage"] = "beautify" };
        r.Server.Tamper[ConfigPath] = body => Json(Bodies[name](JsonNode.Parse(body)!.AsObject()));

        await RunLoopAsync(r, () => r.Service.LastError is not null);

        Assert.Equal("config_invalid", r.Service.LastError); // nicht „apply_failed“: die Ausnahme entsteht gar nicht erst
    }

    /// <summary>Ein Intervall jenseits von <c>Task.Delay</c> beendete die Schleife trotz ihres Fehlerfangs (und nach jedem Neustart).</summary>
    [Fact]
    public async Task Riesiges_Intervall_beendet_die_Abgleich_Schleife_nicht()
    {
        using var r = await JoinedAsync();
        r.Server.Settings["refine"] = new JsonObject { ["stage"] = "beautify" };
        r.Server.Tamper[ConfigPath] = body => Json(With(JsonNode.Parse(body)!.AsObject(), "syncIntervalSec", "2147483647"));

        await RunLoopAsync(r, () => r.Settings.Refine.Stage == "beautify");

        Assert.Equal(ManagementCache.MaxSyncIntervalSec, r.Service.SyncIntervalSec);
        Assert.Equal(ManagementCache.MaxSyncIntervalSec, new ManagementCache(r.F.DataDir).Load().SyncIntervalSec);
    }

    /// <summary>Startet die Abgleich-Schleife, wartet auf <paramref name="synced"/> und prüft, dass sie danach noch läuft.</summary>
    private static async Task RunLoopAsync(ManagementRig r, Func<bool> synced)
    {
        using var cts = new CancellationTokenSource();
        var run = Task.Run(() => r.Service.RunAsync(cts.Token));
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!synced() && !run.IsCompleted && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }
        await Task.WhenAny(run, Task.Delay(500));
        Assert.False(run.IsCompleted, "Schleife endete: " + run.Exception?.InnerException?.Message);
        await cts.CancelAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(10));
    }

    private static IEnumerable<string[]> Paths(JsonObject o, string[] prefix)
    {
        foreach (var (name, value) in o)
        {
            string[] path = [.. prefix, name];
            yield return path;
            foreach (var below in value is JsonObject child ? Paths(child, path) : [])
            {
                yield return below;
            }
        }
    }

    private static string Replace(JsonObject config, string[] path, JsonNode? value)
    {
        var parent = path[..^1].Aggregate(config, (o, name) => o[name]!.AsObject());
        parent[path[^1]] = value;
        return config.ToJsonString();
    }
}
