using System.Text;
using System.Text.Json.Nodes;
using WhisperLoom.App.Management;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Tests.Management;

/// <summary>Gemeinsame Helfer für fehlerhafte Antworten des Firmen-Servers.</summary>
internal static class MalformedKit
{
    public const string ConfigPath = "/api/v1/config";

    /// <summary>Verbundenes Gerät mit Firmen-Key (Verteilt-Modus), fester Stufe und eigenem Key des Nutzers.</summary>
    public static async Task<ManagementRig> JoinedAsync(string keyMode = "distribute")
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
    public static string State(ManagementRig r)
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

    public static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    /// <summary>Setzt ein Feld der obersten Ebene auf rohen JSON-Text (auch solchen, den <see cref="JsonNode"/> nicht schriebe).</summary>
    public static string With(JsonObject config, string name, string raw)
    {
        config.Remove(name);
        return "{" + $"\"{name}\":{raw}," + config.ToJsonString()[1..];
    }

    public static string Without(JsonObject config, string name)
    {
        config.Remove(name);
        return config.ToJsonString();
    }

    /// <summary>Schreibt das Feld im Abschnitt (null = oberste Ebene) ein zweites Mal davor.</summary>
    public static string Twice(JsonObject config, string? section, string name)
    {
        var parent = section is null ? config : config[section]!.AsObject();
        var doubled = "{" + $"\"{name}\":{parent[name]!.ToJsonString()}," + parent.ToJsonString()[1..];
        return section is null ? doubled : With(config, section, doubled);
    }
}
