using System.Text.Json.Nodes;
using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Management;

/// <summary>Ergebnis einer Server-Konfiguration: neue Werte, Richtlinie und die Firmen-Keys (nur Verteilt-Modus).</summary>
/// <param name="CompanyKeys">Zugangsname → Key; leer im Proxy-Modus. Erscheint nie in Meldungen.</param>
/// <param name="DroppedKeys">Eigene Keys des Nutzers, die nach der Konfiguration an ein anderes Ziel gingen (Zugang bzw. eigener
/// Anbieter mit neuem Anbieter, Host oder manuellem Proxy, Eintrag entfernt): vor dem Übernehmen löschen (W2-LOCAL R-K1-1, W2-FIX K-1).</param>
public sealed record ConfigPlan(WhisperLoomSettings? Settings, PolicySettings Policy, string KeyMode,
    IReadOnlyDictionary<string, string> CompanyKeys, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings)
{
    public bool CanApply => Settings is not null && Errors.Count == 0;

    public IReadOnlyList<KeyDrop> DroppedKeys { get; init; } = [];

    /// <summary>TD-A4: Fest-Pfade, deren abgeschaltetes Modell auf den Nachfolger ging (fürs Log, nur Pfade).</summary>
    public IReadOnlyList<string> RetiredFixed { get; init; } = [];

    /// <summary>Verteilt-Modus: Key-Name → Ziel, für das der Firmen-Key bestimmt ist (Zugang bzw. eigener Anbieter).</summary>
    public IReadOnlyDictionary<string, KeyTarget> KeyTargets { get; init; } = new Dictionary<string, KeyTarget>();

    /// <summary>
    /// F3: Felder der Server-Antwort, die nicht auf der Positivliste stehen und verworfen wurden (<see cref="ConfigFields"/>).
    /// Die Namen stammen vom Server: fürs Log nur die Anzahl.
    /// </summary>
    public IReadOnlyList<string> StrippedFields { get; init; } = [];

    /// <summary>Kennung, warum die Antwort schon beim Lesen abgelehnt wurde (<see cref="SyncFormatException.Code"/>, ohne Kennung die
    /// Fehlerklasse), fürs Log; sonst null.</summary>
    public string? RejectCode { get; init; }

    public override string ToString() => $"ConfigPlan(keyMode={KeyMode}, keys={CompanyKeys.Count}, drops={DroppedKeys.Count}, errors={Errors.Count})";
}

/// <summary>
/// Antwort von <c>GET /api/v1/config</c> (<c>docs/server-api.md</c> §3.3) anwenden wie eine Provisioning-Datei
/// (<see cref="Provisioning.Plan"/>): Werte, drei Stufen, Keys. Zusätzlich:
/// <list type="bullet">
/// <item>Proxy-Modus: Zugänge, die der Server als <c>custom</c> mit der Proxy-Adresse setzt, werden zum Eintrag
/// <see cref="CompanyProvider.EntryId"/> (Key = Geräte-Token, nur an diesen Eintrag); <c>secrets.stt</c> und
/// <c>secrets.llm</c> sind Fest (kein Key-Feld).</item>
/// <item>Verteilt-Modus: jeder verteilte Key ist Fest (<c>secrets.&lt;zugang&gt;</c>) und an sein Ziel gebunden: Anbieter und
/// Adresse des Zugangs werden Fest, das Ziel steht in <see cref="ConfigPlan.KeyTargets"/> (Prüfung im
/// <see cref="CompanySecretStore"/>). Zugänge auf den Firmen-Proxy fallen zurück auf <c>custom</c> mit Proxy-Adresse
/// (<see cref="Detach"/>).</item>
/// <item>Gerätezustand bleibt (<c>management.serverUrl</c>, <c>deviceId</c>); Zustand <c>approved</c>, Firmenname und
/// Key-Modus kommen vom Server.</item>
/// </list>
/// </summary>
public static class ConfigApply
{
    private static readonly string[] Sections = ["stt", "sttFallback", "llm", "llmFallback"];

    /// <summary>
    /// Entfernt aus <c>policy.levels</c> und der Liste <c>policy.lockSettings</c> jeden Pfad, der nur noch auf Gestrichenes
    /// zeigt: ein gestrichenes Feld, etwas darunter oder einen Abschnitt, von dem nach dem Streichen nichts übrig ist.
    /// Verglichen wird wie in der Richtlinie ohne Groß-/Kleinschreibung (<see cref="ManagedPaths"/>), in der Liste ohne
    /// Leerraum am Rand (den kürzt <see cref="PolicySettings"/> später auch).
    /// </summary>
    private static void DropFromPolicy(SyncDocument file, IReadOnlyList<string> stripped)
    {
        bool Gone(string path) => stripped.Any(s => ManagedPaths.IsAtOrBelow(path, s)
            || (ManagedPaths.IsAtOrBelow(s, path) && ManagedPaths.Find(file.Settings, path) is null));

        if (file.Policy?["levels"] is JsonObject levels)
        {
            foreach (var path in levels.Select(l => l.Key).Where(Gone).ToList())
            {
                levels.Remove(path);
            }
        }
        if (file.Policy?["lockSettings"] is JsonArray locks)
        {
            foreach (var entry in locks.Where(n => n is JsonValue v && v.TryGetValue<string>(out var path) && Gone(path.Trim())).ToList())
            {
                locks.Remove(entry);
            }
        }
    }

    /// <param name="storedKeys">Namen der eigenen Keys im rohen Nutzer-Store (<see cref="StoredKeyCandidates"/>); null = alle
    /// Zugänge und eigenen Anbieter gelten als gespeichert (lieber einmal zu viel löschen).</param>
    public static ConfigPlan Plan(WhisperLoomSettings current, JsonObject config, long nowMs, IReadOnlyCollection<string>? storedKeys = null)
    {
        var keyMode = KeyMode(config);
        var root = Root(config, keyMode);

        ProvisioningPlan plan;
        IReadOnlyList<string> stripped;
        try
        {
            var file = SyncDocument.Parse(root.ToJsonString());
            // F3: nach Parse (Migration, Köder-Namen abgewiesen) und vor jeder Regel nur die Felder der Positivliste.
            stripped = ConfigFields.Strip(file.Settings);
            // Was gestrichen ist, hinterlässt auch keine Stufe (sonst „Vorgabe ohne Wert“ für die ganze Antwort bzw. eine
            // Sperre auf dem Gerätewert) und keinen Namen bei den abgeschalteten Modellen (deren Pfade gehen ins Log).
            DropFromPolicy(file, stripped);
            file = file with { RetiredModels = [.. (file.RetiredModels ?? []).Where(p => ConfigFields.Allowed.Contains(p))] };
            // Keine Drops hier: die zählen erst nach Attach/Detach auf dem Endstand (unten).
            plan = Provisioning.Plan(current, file, []);
        }
        catch (Exception e)
        {
            // Hier ist noch nichts geschrieben: Was sich nicht berechnen lässt (z. B. die Zahl 1e99999999999), ist abgelehnt.
            var reason = e is SyncFormatException or NotSupportedException ? e.Message : e.GetType().Name;
            return new ConfigPlan(null, PolicySettings.None, keyMode, new Dictionary<string, string>(), [reason], [])
            {
                RejectCode = (e as SyncFormatException)?.Code ?? e.GetType().Name,
            };
        }
        if (!plan.CanApply)
        {
            return new ConfigPlan(null, PolicySettings.None, keyMode, new Dictionary<string, string>(), plan.Errors, plan.Warnings);
        }

        var settings = plan.Settings!;
        var m = settings.Management;
        m.ServerUrl = current.Management.ServerUrl;
        m.DeviceId = current.Management.DeviceId;
        m.Code = "";
        m.State = "approved";
        m.KeyMode = keyMode;
        m.LastSync = nowMs;
        if (config["tenantName"] is JsonValue t && t.TryGetValue<string>(out var tenant) && tenant.Length > 0)
        {
            m.TenantName = tenant;
        }

        var warnings = plan.Warnings.ToList();
        var allowed = plan.Policy.AllowedProviders;
        if (keyMode == "proxy")
        {
            var proxy = (config["proxy"] as JsonObject)?["baseUrl"] is JsonValue u && u.TryGetValue<string>(out var url) ? url : "";
            if (CompanyProvider.Targets(CompanyProvider.ProxyBaseUrl(m.ServerUrl), proxy))
            {
                Attach(settings, proxy);
                if (allowed is not null && allowed.Contains(ProviderCatalog.CustomId))
                {
                    allowed = [.. allowed, CompanyProvider.EntryId];
                }
            }
            else
            {
                // Der Server meldet eine andere Basis-Adresse (WL_BASE_URL) als die, mit der das Gerät verbunden ist.
                warnings.Add("proxy.baseUrl: passt nicht zur Server-Adresse des Geräts; Firmen-Proxy nicht genutzt");
            }
        }
        else
        {
            Detach(settings);
        }

        var keys = keyMode == "distribute" ? plan.Secrets : new Dictionary<string, string>();
        var targets = Targets(settings, keys);
        IEnumerable<string> locked = keyMode == "proxy"
            ? new[] { SecretNames.Stt, SecretNames.Llm }.Select(n => "secrets." + n)
            : keys.Keys.Where(SecretNames.All.Contains).SelectMany(n => new[] { "secrets." + n, Section(n) + ".providerId", Section(n) + ".baseUrl" });
        var policy = plan.Policy with
        {
            Locked = [.. plan.Policy.Locked.Concat(locked).Distinct(StringComparer.OrdinalIgnoreCase)],
            AllowedProviders = allowed,
        };
        // W2-FIX K-1/M-1: volle K1-Regel über alle eigenen Keys (Zugänge, eigene Anbieter, manueller Proxy). Verteilte
        // Firmen-Keys liegen in einer eigenen Ablage und ersetzen den eigenen Key gleichen Namens nicht: kein Abzug.
        var drops = Provisioning.KeyDrops(current, settings,
            storedKeys ?? Provisioning.CandidateKeys(current, settings.Providers.Custom.Select(c => ProvidersSettings.CustomPrefix + c.Id)), []);
        warnings.AddRange(Provisioning.DropWarnings(drops));
        return new ConfigPlan(settings, policy, keyMode, keys, [], warnings)
        {
            DroppedKeys = drops, KeyTargets = targets, RetiredFixed = plan.RetiredFixed, StrippedFields = stripped,
        };
    }

    /// <summary>
    /// Key-Namen, die der Aufrufer im rohen Nutzer-Store nachsehen muss: Zugänge, eigene Anbieter vorher und aus der Konfiguration
    /// (auch verwaiste Keys gleicher ID, Prüfrunde 1 K-1).
    /// </summary>
    public static IReadOnlyCollection<string> StoredKeyCandidates(WhisperLoomSettings current, JsonObject config)
    {
        IEnumerable<string> incoming;
        try
        {
            incoming = SyncImport.ProviderKeyNames(SyncDocument.Parse(Root(config, KeyMode(config)).ToJsonString()));
        }
        catch (Exception)
        {
            incoming = []; // Plan lehnt die Konfiguration dann ohnehin ab.
        }
        return Provisioning.CandidateKeys(current, incoming);
    }

    private static string KeyMode(JsonObject config) =>
        config["keyMode"] is JsonValue k && k.TryGetValue<string>(out var mode) && mode == "distribute" ? "distribute" : "proxy";

    /// <summary>Konfiguration als Provisioning-Datei: Einstellungen, Richtlinie und (nur Verteilt-Modus) Keys.</summary>
    private static JsonObject Root(JsonObject config, string keyMode)
    {
        var root = config["settings"] is JsonObject s ? (JsonObject)s.DeepClone() : new JsonObject { ["schemaVersion"] = 1 };
        root.Remove(SyncDocument.SecretsSection);
        root[SyncDocument.PolicySection] = config["policy"] is JsonObject p ? p.DeepClone() : new JsonObject();
        if (keyMode == "distribute" && config["secrets"] is JsonObject secrets)
        {
            root[SyncDocument.SecretsSection] = secrets.DeepClone();
        }
        return root;
    }

    /// <summary>Abschnitt der Einstellungen zu einem Zugangsnamen (<c>stt_fallback</c> → <c>sttFallback</c>).</summary>
    public static string Section(string access) => access switch
    {
        SecretNames.Stt => "stt",
        SecretNames.SttFallback => "sttFallback",
        SecretNames.Llm => "llm",
        _ => "llmFallback",
    };

    /// <summary>Ziel je verteiltem Key: Zugang → (Anbieter, Adresse); eigener Anbieter → (ID, Adresse des Eintrags).</summary>
    private static Dictionary<string, KeyTarget> Targets(WhisperLoomSettings s, IReadOnlyDictionary<string, string> keys)
    {
        var targets = new Dictionary<string, KeyTarget>(StringComparer.Ordinal);
        foreach (var name in keys.Keys)
        {
            if (SecretNames.All.Contains(name))
            {
                var (providerId, baseUrl, _) = Access(s, Section(name));
                targets[name] = new KeyTarget(providerId, baseUrl);
            }
            else if (SecretNames.IsProviderKey(name)
                && s.Providers.Custom.FirstOrDefault(c => ProvidersSettings.CustomPrefix + c.Id == name) is { } entry)
            {
                targets[name] = new KeyTarget(name, entry.BaseUrl ?? "");
            }
        }
        return targets;
    }

    /// <summary>Zugänge <c>custom</c> + Proxy-Adresse → Eintrag „Firma“ (Adresse kommt dann aus dem Eintrag).</summary>
    private static void Attach(WhisperLoomSettings s, string proxy)
    {
        foreach (var section in Sections)
        {
            var (providerId, baseUrl, set) = Access(s, section);
            if (providerId == ProviderCatalog.CustomId && CompanyProvider.Targets(proxy, baseUrl))
            {
                set(CompanyProvider.EntryId, "");
            }
        }
    }

    /// <summary>
    /// Zugänge auf den Eintrag „Firma“ wieder auf <c>custom</c> mit Proxy-Adresse (Verlassen, Wechsel auf Verteilt-Modus):
    /// ohne Firmen-Anbindung gäbe es den Eintrag nicht mehr, die Einstellungen wären sonst ungültig. Ein eigener Key, der
    /// vorher nicht dorthin ging, verwirft der Aufrufer nach K1 (<see cref="ManagementService.LeaveAsync"/>, W2-FIX H-1).
    /// </summary>
    public static void Detach(WhisperLoomSettings s)
    {
        var proxy = s.Management.ServerUrl.Length > 0 ? CompanyProvider.ProxyBaseUrl(s.Management.ServerUrl) : "";
        foreach (var section in Sections)
        {
            var (providerId, _, set) = Access(s, section);
            if (providerId == CompanyProvider.EntryId)
            {
                set(ProviderCatalog.CustomId, proxy);
            }
        }
    }

    internal static (string ProviderId, string BaseUrl, Action<string, string> Set) Access(WhisperLoomSettings s, string section) => section switch
    {
        "stt" => (s.Stt.ProviderId, s.Stt.BaseUrl, (id, url) => { s.Stt.ProviderId = id; s.Stt.BaseUrl = url; }),
        "sttFallback" => (s.SttFallback.ProviderId, s.SttFallback.BaseUrl, (id, url) => { s.SttFallback.ProviderId = id; s.SttFallback.BaseUrl = url; }),
        "llm" => (s.Llm.ProviderId, s.Llm.BaseUrl, (id, url) => { s.Llm.ProviderId = id; s.Llm.BaseUrl = url; }),
        _ => (s.LlmFallback.ProviderId, s.LlmFallback.BaseUrl, (id, url) => { s.LlmFallback.ProviderId = id; s.LlmFallback.BaseUrl = url; }),
    };

    /// <summary>Darf der Nutzer die Anbindung lösen? Nur wenn <c>management.allowLeave</c> nicht Fest auf <c>false</c> steht.</summary>
    public static bool CanLeave(WhisperLoomSettings settings, PolicySettings policy) =>
        !policy.IsLocked(ManagedPaths.AllowLeave) || settings.Management.AllowLeave;
}
