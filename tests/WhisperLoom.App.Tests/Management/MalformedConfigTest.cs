using System.Text;
using System.Text.Json.Nodes;
using WhisperLoom.App.Management;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Tests.Management;

/// <summary>
/// WL-DUPFIELD: Eine fehlerhafte Antwort des Firmen-Servers wird nur abgelehnt: kein Absturz, nichts halb geschrieben, der
/// nächste Abgleich mit sauberer Antwort läuft durch. Echter <see cref="ManagementService"/> gegen den Fake-Server.
/// </summary>
public sealed class MalformedConfigTest
{
    private const string ConfigPath = "/api/v1/config";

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
        ["leeres Objekt"] = _ => "{}",
        ["Fehlerobjekt mit Status 200"] = _ => """{"error":"service_unavailable","message":"Wartung"}""",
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

    /// <summary>Jede Stelle der Konfiguration einmal mit jedem anderen JSON-Typ: angewandt oder abgelehnt, nie eine Ausnahme.</summary>
    [Theory]
    [InlineData("proxy")]
    [InlineData("distribute")]
    public async Task Kein_falscher_Typ_an_irgendeiner_Stelle_wirft(string keyMode)
    {
        using var r = await JoinedAsync(keyMode);
        var paths = Paths(r.Server.BuildConfig(), []).ToList();
        Assert.True(paths.Count > 15, "zu wenige Stellen: " + paths.Count);
        var failures = new List<string>();
        foreach (var path in paths)
        {
            foreach (var wrong in new[] { "null", "true", "5", "-1.5e400", "\"x\"", "\"\"", "[]", "[null]", "{}", """{"x":{"y":[1]}}""" })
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

    /// <summary>Ein Intervall jenseits von <c>Task.Delay</c> beendete die Schleife trotz ihres Fehlerfangs (und nach jedem Neustart).</summary>
    [Fact]
    public async Task Riesiges_Intervall_beendet_die_Abgleich_Schleife_nicht()
    {
        using var r = await JoinedAsync();
        r.Server.Settings["refine"] = new JsonObject { ["stage"] = "beautify" };
        r.Server.Tamper[ConfigPath] = body => Json(With(JsonNode.Parse(body)!.AsObject(), "syncIntervalSec", "2147483647"));

        using var cts = new CancellationTokenSource();
        var run = Task.Run(() => r.Service.RunAsync(cts.Token));
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (r.Settings.Refine.Stage != "beautify" && !run.IsCompleted && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }
        await Task.WhenAny(run, Task.Delay(500));
        Assert.False(run.IsCompleted, "Schleife endete: " + run.Exception?.InnerException?.Message);
        Assert.Equal(ManagementCache.MaxSyncIntervalSec, r.Service.SyncIntervalSec);
        Assert.Equal(ManagementCache.MaxSyncIntervalSec, new ManagementCache(r.F.DataDir).Load().SyncIntervalSec);

        await cts.CancelAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Theory]
    [InlineData("""{"state":"approved","state":"approved"}""")]
    [InlineData("""{"state":"approved","zusatz":"\ud800"}""")]
    [InlineData("""{"deviceId":"d_1","tenantName":"Muster GmbH"}""")]
    [InlineData("""{"state":5}""")]
    [InlineData("<html>")]
    [InlineData("")]
    public async Task Fehlerhafter_Geraetezustand_aendert_nichts(string body)
    {
        using var r = await JoinedAsync();
        var before = State(r);
        r.Server.Tamper["/api/v1/device"] = _ => Json(body);

        Assert.Equal(SyncOutcome.Failed, await r.Service.SyncAsync(CancellationToken.None));
        Assert.Equal("internal_error", r.Service.LastError);
        Assert.Equal(before, State(r)); // vorher: Zustand „pending“, Firmen-Zugänge aus

        r.Server.Tamper.Clear();
        Assert.Equal(SyncOutcome.NotModified, await r.Service.SyncAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData("""{"deviceToken":"wld_a","deviceToken":"wld_b","state":"approved"}""")]
    [InlineData("""{"deviceToken":"","state":"approved"}""")]
    [InlineData("""{"deviceToken":"wld_a\nb","state":"approved"}""")]
    [InlineData("""{"deviceToken":"wld_ä","state":"approved"}""")]
    [InlineData("""{"deviceToken":"wld_a"}""")]
    [InlineData("<html>")]
    public async Task Fehlerhafte_Antwort_beim_Verbinden_speichert_kein_Token(string body)
    {
        using var r = new ManagementRig();
        r.Server.AutoApprove = true;
        r.Server.Tamper["/api/v1/enroll"] = _ => Json(body);

        var e = await Assert.ThrowsAsync<ManagementException>(r.JoinAsync);
        Assert.Equal("internal_error", e.Error);
        Assert.DoesNotContain("wld_", e.Message, StringComparison.Ordinal);
        Assert.Empty(r.User.Values);
        Assert.Equal("none", r.Settings.Management.State);

        r.Server.Tamper.Clear();
        r.Server.Devices.Clear();
        Assert.Equal(SyncOutcome.Synced, await r.JoinAsync());
    }

    [Theory]
    [InlineData("""{"deviceToken":"wld_a","deviceToken":"wld_b"}""")]
    [InlineData("""{"deviceToken":"wld_a\nb"}""")]
    [InlineData("")]
    public async Task Fehlerhafte_Token_Rotation_behaelt_das_alte_Token(string body)
    {
        using var r = await JoinedAsync();
        var token = r.User.Values[SecretNames.Device];
        r.Server.Only.Rotate = true;
        r.Server.Tamper["/api/v1/device/token"] = _ => Json(body);

        Assert.Equal(SyncOutcome.Failed, await r.Service.SyncAsync(CancellationToken.None));
        Assert.Equal("internal_error", r.Service.LastError);
        Assert.Equal(token, r.User.Values[SecretNames.Device]);

        // Das alte Token gilt, bis das neue benutzt wurde (server-api.md §3.4): der nächste Abgleich läuft.
        r.Server.Tamper.Clear();
        Assert.Equal(SyncOutcome.NotModified, await r.Service.SyncAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData("""{"error":"device_unknown","error":"device_unknown"}""")]
    [InlineData("""{"error":"device_blocked","message":"\ud800"}""")]
    public async Task Fehlerhafte_Fehlerantwort_sperrt_und_widerruft_nichts(string body)
    {
        using var r = await JoinedAsync();
        r.Server.TenantBlocked = true; // /config antwortet 403
        var before = State(r);
        r.Server.Tamper[ConfigPath] = _ => Json(body);

        Assert.Equal(SyncOutcome.Failed, await r.Service.SyncAsync(CancellationToken.None));
        Assert.Equal("http_403", r.Service.LastError);
        Assert.Equal(before, State(r));
    }

    [Fact]
    public async Task Unbekannter_Zeichensatz_der_Antwort_wird_abgelehnt()
    {
        using var r = await JoinedAsync();
        r.Server.Settings["refine"] = new JsonObject { ["stage"] = "beautify" };
        var before = State(r);
        r.Server.Tamper[ConfigPath] = body =>
        {
            var content = new ByteArrayContent(Encoding.UTF8.GetBytes(body));
            content.Headers.TryAddWithoutValidation("Content-Type", "application/json; charset=gibt-es-nicht");
            return content;
        };

        Assert.Equal(SyncOutcome.Failed, await r.Service.SyncAsync(CancellationToken.None));
        Assert.Equal("config_invalid", r.Service.LastError);
        Assert.Equal(before, State(r));
    }

    /// <summary>Verbundenes Gerät mit Firmen-Key (Verteilt-Modus), fester Stufe und eigenem Key des Nutzers.</summary>
    private static async Task<ManagementRig> JoinedAsync(string keyMode = "distribute")
    {
        var r = new ManagementRig();
        r.Server.AutoApprove = true;
        r.Server.KeyMode = keyMode;
        r.Server.Secrets = new JsonObject { ["groq"] = "test-key-not-real-7" };
        r.Server.Settings["refine"] = new JsonObject { ["stage"] = "polish" };
        r.Server.Levels["refine.stage"] = "fixed";
        if (keyMode == "distribute")
        {
            r.Server.Settings["stt"] = new JsonObject { ["providerId"] = "groq" };
            r.Server.Levels["stt.providerId"] = "fixed";
        }
        r.Server.Policy["allowedProviders"] = new JsonArray("groq", "custom");
        r.Server.Policy["historyEnabled"] = true;
        r.User.Values[SecretNames.SttFallback] = "test-key-not-real-8";
        Assert.Equal(SyncOutcome.Synced, await r.JoinAsync());
        Assert.Equal("polish", r.Settings.Refine.Stage);
        return r;
    }

    /// <summary>Alles, was ein Abgleich schreibt: Keys, Einstellungen und Richtlinie (Speicher und Platte), Zwischenspeicher.</summary>
    private static string State(ManagementRig r)
    {
        var s = new StringBuilder();
        foreach (var (label, store) in new[] { ("company", r.Company), ("user", r.User) })
        {
            foreach (var (name, value) in store.Values.OrderBy(v => v.Key, StringComparer.Ordinal))
            {
                s.AppendLine($"{label} {name}={value}");
            }
        }
        s.AppendLine(SettingsJson.Serialize(r.Settings)).AppendLine(PolicyJson.Serialize(r.Policy));
        s.AppendLine($"etag={r.Cache.ETag} proxy={r.Cache.ProxyBaseUrl} interval={r.Cache.SyncIntervalSec}");
        s.AppendLine(string.Join(",", r.Cache.KeyTargets.OrderBy(t => t.Key, StringComparer.Ordinal)));
        foreach (var file in Directory.GetFiles(r.F.DataDir, "*.json").Order(StringComparer.Ordinal))
        {
            s.AppendLine(Path.GetFileName(file)).AppendLine(File.ReadAllText(file));
        }
        return s.ToString();
    }

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    /// <summary>Setzt ein Feld der obersten Ebene auf rohen JSON-Text (auch solchen, den <see cref="JsonNode"/> nicht schriebe).</summary>
    private static string With(JsonObject config, string name, string raw)
    {
        config.Remove(name);
        return "{" + $"\"{name}\":{raw}," + config.ToJsonString()[1..];
    }

    private static string Without(JsonObject config, string name)
    {
        config.Remove(name);
        return config.ToJsonString();
    }

    /// <summary>Schreibt das Feld im Abschnitt (null = oberste Ebene) ein zweites Mal davor.</summary>
    private static string Twice(JsonObject config, string? section, string name)
    {
        var parent = section is null ? config : config[section]!.AsObject();
        var doubled = "{" + $"\"{name}\":{parent[name]!.ToJsonString()}," + parent.ToJsonString()[1..];
        return section is null ? doubled : With(config, section, doubled);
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
