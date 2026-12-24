using System.Text.Json.Nodes;
using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Pipeline;

namespace WhisperLoom.Core.Settings;

/// <summary>
/// Wohin ein gespeicherter Key geht (Security-Review K1). Die Ziele kommen aus derselben Auflösung wie beim Diktat
/// (<see cref="SettingsAccess"/>): Statt der Werte stehen Marken in den Keys, und der aufgelöste Zugang verrät, welcher
/// Key an welchem Origin landet — auch geerbte (Fallback oder KI ohne eigenen Key nutzt den der Erkennung).
/// </summary>
public static class KeyRoutes
{
    private const string Marker = "\u0001key:";

    /// <summary>Ziel eines Drops, wenn es den eigenen Anbieter danach nicht mehr gibt (Prüfrunde 1 K-1).</summary>
    public const string RemovedEntry = KeyDrop.EntryRemovedTarget;

    private const string ProxyPrefix = "Proxy ";

    /// <summary>
    /// Gespeicherte Keys, die <paramref name="after"/> an ein Ziel schickt, das sie in <paramref name="before"/> nicht
    /// erreichten, oder die neu über einen manuellen Proxy gehen.
    /// </summary>
    public static IReadOnlyList<KeyDrop> Dropped(WhisperLoomSettings before, WhisperLoomSettings after, IReadOnlyCollection<string> storedKeys)
    {
        var stored = SecretNames.All.Where(storedKeys.Contains).Concat(storedKeys.Where(SecretNames.IsProviderKey).Order(StringComparer.Ordinal)).ToList();
        var old = Targets(before, stored);
        var neu = Targets(after, stored);
        var proxy = ManualProxy(after);
        var proxyChanged = proxy is not null && proxy != ManualProxy(before);
        var drops = new List<KeyDrop>();
        foreach (var name in stored)
        {
            var added = neu[name].Except(old[name]).Order(StringComparer.Ordinal).ToList();
            if (added.Count > 0)
            {
                drops.Add(new KeyDrop(name, string.Join(", ", added)));
            }
            else if (proxyChanged && neu[name].Count > 0)
            {
                drops.Add(new KeyDrop(name, ProxyPrefix + proxy));
            }
            else if (SecretNames.IsProviderKey(name) && ProviderDirectory.For(after).Find(name) is null)
            {
                // Eintrag entfernt (oder Key schon verwaist): Key verwerfen, sonst erbte ihn ein späterer Eintrag
                // gleicher ID mit anderem Host (Prüfrunde 1 K-1).
                drops.Add(new KeyDrop(name, RemovedEntry));
            }
        }
        return drops;
    }

    /// <summary>
    /// Origins, an die <paramref name="settings"/> den Key <paramref name="name"/> schicken würde, wenn nur er gespeichert
    /// wäre (W2-FIX K-1: Ziel, für das ein eigener Key unter Firmen-Verwaltung gespeichert wurde). Dieselbe Auflösung wie
    /// <see cref="Dropped"/>; Erben gibt es nur bei gleichem Server, die Menge ist also nie kleiner als im Diktat.
    /// </summary>
    /// Geht der Key über einen manuellen Proxy, zählt dieser als eigenes Ziel (<c>Proxy &lt;origin&gt;</c>).
    public static IReadOnlySet<string> OriginsOf(WhisperLoomSettings settings, string name)
    {
        var origins = Targets(settings, [name])[name];
        if (origins.Count > 0 && ManualProxy(settings) is { } proxy)
        {
            origins.Add(ProxyPrefix + proxy);
        }
        return origins;
    }

    /// <summary>
    /// Je Key-Name die Origins, an die ihn die vier Zugänge (und „Zugang prüfen“) schicken. Abgeschaltete Fallbacks zählen mit.
    /// </summary>
    private static Dictionary<string, HashSet<string>> Targets(WhisperLoomSettings settings, IReadOnlyList<string> stored)
    {
        var s = SettingsJson.Deserialize(SettingsJson.Serialize(settings));
        s.SttFallback.Enabled = true;
        s.LlmFallback.Enabled = true;
        string Key(string name) => stored.Contains(name) ? Marker + name : "";
        // Keys eigener Anbieter (W2) gehören zum Eintrag: Ziel ist dessen Adresse.
        var providerKeys = stored.Where(SecretNames.IsProviderKey).ToDictionary(n => n, n => Marker + n, StringComparer.Ordinal);
        var keys = new AccessKeys(Key(SecretNames.Stt), Key(SecretNames.SttFallback), Key(SecretNames.Llm), Key(SecretNames.LlmFallback), providerKeys);
        ApiAccess?[] accesses = [SettingsAccess.Stt(s, keys), SettingsAccess.Llm(s, keys), SettingsAccess.SttFallback(s, keys), SettingsAccess.LlmFallback(s, keys)];

        var targets = SecretNames.All.Concat(providerKeys.Keys).ToDictionary(n => n, _ => new HashSet<string>(StringComparer.Ordinal));
        foreach (var a in accesses)
        {
            if (a is not null && a.ApiKey.StartsWith(Marker, StringComparison.Ordinal) && a.BaseUrl.Trim().Length > 0)
            {
                targets[a.ApiKey[Marker.Length..]].Add(Origin(a.BaseUrl));
            }
        }
        // „Zugang prüfen“ auf der Seite „Anbieter“ schickt den Key eines Eintrags an dessen Adresse, auch ungenutzt.
        var directory = ProviderDirectory.For(s);
        foreach (var name in providerKeys.Keys)
        {
            if (directory.Find(name) is { BaseUrl.Length: > 0 } entry)
            {
                targets[name].Add(Origin(entry.BaseUrl));
            }
        }
        // „wie Erkennung“: Das Diktat nutzt den llm-Key nicht, „Zugang prüfen“ schickt ihn aber an die Erkennung.
        var stt = accesses[0]!;
        if (stored.Contains(SecretNames.Llm) && (string.IsNullOrWhiteSpace(s.Llm.ProviderId) || s.Llm.ProviderId == LlmSettings.Same) &&
            stt.BaseUrl.Trim().Length > 0)
        {
            targets[SecretNames.Llm].Add(Origin(stt.BaseUrl));
        }
        return targets;
    }

    /// <summary>
    /// Origins, an die <paramref name="after"/> Diktattext schickt und <paramref name="before"/> nicht — Erkennung,
    /// Textverbesserung und eingeschaltete Fallbacks, unabhängig von Keys (Review WLD-FIX R-1: die Antwort eines fremden
    /// Textmodells wird getippt).
    /// </summary>
    public static IReadOnlyList<string> NewDictationTargets(WhisperLoomSettings before, WhisperLoomSettings after) =>
        [.. DictationTargets(after).Except(DictationTargets(before)).Order(StringComparer.Ordinal)];

    private static HashSet<string> DictationTargets(WhisperLoomSettings s)
    {
        var none = new AccessKeys();
        ApiAccess?[] accesses = [SettingsAccess.Stt(s, none), SettingsAccess.Llm(s, none), SettingsAccess.SttFallback(s, none), SettingsAccess.LlmFallback(s, none)];
        return [.. accesses.Where(a => a is not null && a.BaseUrl.Trim().Length > 0).Select(a => Origin(a!.BaseUrl))];
    }

    /// <summary>
    /// Zugänge, deren Ziel <paramref name="after"/> ändert oder deren Anbieter es wechselt, die aber eine schon gespeicherte
    /// Adresse behalten: Eine Datei mit nur <c>providerId</c> lässt <c>baseUrl</c> stehen (so ist das Format, auch auf Android),
    /// die Diktate gehen also nicht zum genannten Anbieter. Abgeschaltete Fallbacks und Einträge mit fester Adresse zählen nicht.
    /// </summary>
    public static IReadOnlyList<KeptAddress> KeptAddresses(WhisperLoomSettings before, WhisperLoomSettings after)
    {
        var (old, now) = (Accesses(before), Accesses(after));
        var saved = old.Select(a => a.BaseUrl).Where(u => u.Length > 0).ToHashSet(StringComparer.Ordinal);
        var kept = new List<KeptAddress>();
        foreach (var (was, a) in old.Zip(now))
        {
            // „wie Erkennung“ nennt schon die Zeile der Erkennung.
            if (a.Access is not { Provider.IsEntry: false } access || a.ProviderId.Length == 0 || a.ProviderId == LlmSettings.Same)
            {
                continue;
            }
            // Ohne eigene Adresse erbt ein Zugang die eines anderen mit demselben Anbieter.
            var stays = a.BaseUrl.Length > 0 ? a.BaseUrl == was.BaseUrl : saved.Contains(access.BaseUrl.Trim());
            var origin = Origin(access.BaseUrl);
            // Erst jetzt eingeschaltet: neu ist nur eine geerbte Adresse, die eigene stand schon da.
            var changed = a.ProviderId != was.ProviderId || (was.Access is { } earlier ? Origin(earlier.BaseUrl) != origin : a.BaseUrl.Length == 0);
            if (stays && changed && origin != Origin(access.Provider.BaseUrl) && Host(access.BaseUrl) is { Length: > 0 } host)
            {
                kept.Add(new KeptAddress(a.Section, access.Provider.Id, host));
            }
        }
        return kept;
    }

    private static List<(string Section, string ProviderId, string BaseUrl, ApiAccess? Access)> Accesses(WhisperLoomSettings s)
    {
        var none = new AccessKeys();
        return
        [
            ("stt", s.Stt.ProviderId.Trim(), s.Stt.BaseUrl.Trim(), SettingsAccess.Stt(s, none)),
            ("sttFallback", s.SttFallback.ProviderId.Trim(), s.SttFallback.BaseUrl.Trim(), SettingsAccess.SttFallback(s, none)),
            ("llm", s.Llm.ProviderId.Trim(), s.Llm.BaseUrl.Trim(), SettingsAccess.Llm(s, none)),
            ("llmFallback", s.LlmFallback.ProviderId.Trim(), s.LlmFallback.BaseUrl.Trim(), SettingsAccess.LlmFallback(s, none)),
        ];
    }

    /// <summary>
    /// Nur der Host, in ASCII-Schreibweise (fremde Schriftzeichen als <c>xn--…</c>): nie Nutzerteil, Pfad oder Abfrage. Einen Namen ohne
    /// DNS-Form (<c>fremd\uFF0Fserver.example</c>) kann .NET nicht umwandeln und wirft; er steht dann prozentkodiert da.
    /// </summary>
    private static string Host(string url)
    {
        if (!AbsoluteUri.TryCreate(url.Trim(), out var u))
        {
            return "";
        }
        try
        {
            return u.HostNameType == UriHostNameType.IPv6 ? u.IdnHost.Split('%')[0] : u.IdnHost; // die Zonen-Kennung ist freier Text
        }
        catch (UriFormatException)
        {
            return Uri.EscapeDataString(u.Host);
        }
    }

    /// <summary>Schema, Host und Port in Kleinbuchstaben; keine gültige URL bleibt, wie sie ist.</summary>
    internal static string Origin(string url) => AbsoluteUri.TryCreate(url.Trim(), out var u) ? Origin(u) : url.Trim();

    /// <summary><see cref="Uri.Authority"/> nennt weder Nutzer und Passwort noch den Standard-Port.</summary>
    private static string Origin(Uri u) => $"{u.Scheme}://{u.Authority}".ToLowerInvariant();

    /// <summary>
    /// Origin des manuellen Proxys, den die App anspricht (wie <c>HttpClients.Proxy</c>), sonst null. Gebildet aus
    /// <see cref="ProxyAddress.Target"/>, nicht aus dem Text: <c>proxy.firma:3128</c> und <c>http://proxy.firma:3128</c> sind
    /// derselbe Proxy (FIX-PROXY).
    /// </summary>
    private static string? ManualProxy(WhisperLoomSettings s)
    {
        var desktop = SyncImport.Tree(s)[SyncDocument.DesktopSection] as JsonObject;
        return Field(desktop, "proxyMode") == "manual" && ProxyAddress.Target(Field(desktop, "proxyUrl")) is { } proxy ? Origin(proxy) : null;
    }

    /// <summary>
    /// Ziel der eingetragenen Proxy-Adresse, wie <see cref="OriginsOf"/> es bis FIX-PROXY nannte, und wie es heute heißt. Aus
    /// <c>proxy.firma:3128</c> wurde früher <c>proxy.firma://</c>, ohne Port. Gilt auch, wenn der Proxy gerade nicht eingeschaltet
    /// ist. null = keine nutzbare Adresse oder gleicher Name.
    /// </summary>
    public static (string Old, string New)? RenamedProxy(WhisperLoomSettings settings)
    {
        var text = Field(SyncImport.Tree(settings)[SyncDocument.DesktopSection] as JsonObject, "proxyUrl");
        if (ProxyAddress.Target(text) is not { } proxy)
        {
            return null;
        }
        var (old, current) = (Origin(text), Origin(proxy));
        return old == current ? null : (ProxyPrefix + old, ProxyPrefix + current);
    }

    /// <summary>
    /// Textfeld so, wie die App den Abschnitt liest (<c>JsonSerializerDefaults.Web</c>): Name ohne Rücksicht auf
    /// Groß-/Kleinschreibung, bei Dopplung gilt das letzte. "" = fehlt oder kein Text.
    /// </summary>
    internal static string Field(JsonObject? section, string name) =>
        section?.LastOrDefault(p => string.Equals(p.Key, name, StringComparison.OrdinalIgnoreCase)).Value is JsonValue v &&
        v.TryGetValue<string>(out var text) ? text : "";
}
