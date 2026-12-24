using System.Text.Json;
using System.Text.Json.Nodes;
using WhisperLoom.Core.Api;
using WhisperLoom.Core.Contracts.Settings;

namespace WhisperLoom.Core.Settings;

/// <summary>Eine Zeile der Import-Vorschau: Pfad, alter und neuer Wert als JSON-Text (null = fehlt).</summary>
/// <param name="Locked">Von IT gesperrt: wird nicht übernommen, <see cref="Old"/> bleibt.</param>
/// <param name="HiddenDiffers">
/// Die Werte sind verschieden, <see cref="Old"/> und <see cref="New"/> aber gleich: Der Unterschied steckt im verdeckten Teil einer
/// Adresse (Zugangsdaten, Abfrage, Pfad) oder in ihrer Schreibweise. Die Oberfläche sagt das dazu.
/// </param>
public sealed record SettingsChange(string Path, string? Old, string? New, bool Locked = false, bool HiddenDiffers = false);

/// <summary>Ergebnis der Vorschau. Übernehmen nur, wenn <see cref="Errors"/> leer ist.</summary>
/// <param name="Settings">Die Einstellungen nach dem Import (Richtlinie schon angewandt); null bei Fehlern.</param>
public sealed record ImportPreview(
    WhisperLoomSettings? Settings,
    IReadOnlyList<SettingsChange> Changes,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings)
{
    public bool CanApply => Settings is not null && Errors.Count == 0;

    /// <summary>Gespeicherte Keys, die beim Übernehmen gelöscht werden: Der Import lenkte sie an ein neues Ziel.</summary>
    public IReadOnlyList<KeyDrop> DroppedKeys { get; init; } = [];

    /// <summary>TD-A4: Pfade, deren abgeschaltetes OpenAI-Modell auf dem zusammengeführten Stand zum Nachfolger wurde.</summary>
    public IReadOnlyList<string> RetiredModels { get; init; } = [];

    /// <summary>
    /// App-Profile (<c>desktop.profiles</c>, Anzeige: Name bzw. Prozess), bei denen der Import „Enter danach“ ausgeschaltet
    /// hat: Enter in eine Konsole ist ein Befehl — das bestätigt der Nutzer im Profil selbst.
    /// </summary>
    public IReadOnlyList<string> EnterDisabled { get; init; } = [];

    /// <summary>Neue Ziele (Origin) für Diktattext — Erkennung, Textverbesserung, eingeschaltete Fallbacks —, auch ohne Key.</summary>
    public IReadOnlyList<string> DictationTargets { get; init; } = [];

    /// <summary>Zugänge, die trotz neuem Anbieter an die gespeicherte Adresse gehen (<see cref="KeyRoutes.KeptAddresses"/>).</summary>
    public IReadOnlyList<KeptAddress> KeptAddresses { get; init; } = [];

    /// <summary>
    /// Eigene Modi, die die Datei neu anlegt oder ändert, mit Name und erster Zeile der Anweisung (Vertrag Nachtrag V2):
    /// die Vorschau nennt sie, damit eine fremde Datei keine Anweisung still austauscht. Sichtbare Texte baut die Oberfläche.
    /// </summary>
    public IReadOnlyList<CustomModeChange> CustomModeChanges { get; init; } = [];

    /// <summary>Warnungen zu eigenen Modi als Daten (Art, Modusname); dieselben Texte stehen auch in <see cref="Warnings"/>.</summary>
    public IReadOnlyList<CustomModeWarning> CustomModeWarnings { get; init; } = [];

    /// <summary>Übrige Warnungen des Imports als Daten (Art); ihre Texte stehen auch in <see cref="Warnings"/>.</summary>
    public IReadOnlyList<ImportWarning> ImportWarnings { get; init; } = [];
}

/// <summary>Ein Zugang, der an eine schon gespeicherte Adresse geht statt zum Server seines Anbieters.</summary>
/// <param name="Section">Abschnitt der Einstellungen: <c>stt</c>, <c>sttFallback</c>, <c>llm</c>, <c>llmFallback</c>.</param>
/// <param name="ProviderId">Anbieter, den der Zugang danach nennt.</param>
/// <param name="Host">Nur der Host des wirklichen Ziels.</param>
public sealed record KeptAddress(string Section, string ProviderId, string Host);

/// <summary>Ein gespeicherter Key (<see cref="Contracts.SecretNames"/>), den ein Import an <paramref name="Target"/> lenken würde.</summary>
/// <param name="Target">Neues Ziel als Origin (<c>https://host</c>) bzw. <c>Proxy http://host:port</c>.</param>
public sealed record KeyDrop(string Name, string Target)
{
    /// <summary>Ziel, wenn es den eigenen Anbieter danach nicht mehr gibt (W2-LOCAL Prüfrunde 1 K-1).</summary>
    public const string EntryRemovedTarget = "(Eintrag entfernt)";

    /// <summary>Der Key gehörte zu einem eigenen Anbieter, den es danach nicht mehr gibt.</summary>
    public bool EntryRemoved => Target == EntryRemovedTarget;
}

/// <summary>
/// Import einer Datei im Format v1 in die aktuellen Einstellungen: Felder der Datei ersetzen die aktuellen, fehlende
/// bleiben (Teil-Dateien sind erlaubt). Der Abschnitt <c>android</c> wird nur durchgereicht (für den Re-Export) und
/// nicht angezeigt. Gesperrte Pfade der Richtlinie bleiben unverändert. <c>secrets</c> und <c>policy</c> übernimmt nur
/// das Provisioning (<see cref="Provisioning"/>), hier gibt es dafür eine Warnung.
/// </summary>
public static class SyncImport
{
    /// <summary>Abschnitt der lokalen Verarbeitung (Desktop, <c>LocalSettings</c> der App).</summary>
    private const string LocalSection = "local";

    /// <summary>Listen, deren Einträge Objekte sind. Bloßer Text darin ist ein falscher Typ und erscheint in der Änderungsliste nur als <c>***</c>.</summary>
    private static readonly HashSet<string> ObjectLists = new(["providers.custom", "refine.customModes", "desktop.profiles"], StringComparer.OrdinalIgnoreCase);

    /// <summary>Abschnitte, die in frischen Einstellungen noch fehlen.</summary>
    private static readonly HashSet<string> OptionalSections = new([SyncDocument.DesktopSection, LocalSection], StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Vorschau eines Imports aus einer fremden Datei. Schutzregeln: <c>stt.vocabularyFile</c> wird nie übernommen;
    /// lenkt die Datei einen gespeicherten Key an ein neues Ziel (Adresse, Anbieter oder manueller Proxy), steht er in
    /// <see cref="ImportPreview.DroppedKeys"/> und der Aufrufer löscht ihn beim Übernehmen.
    /// </summary>
    /// <param name="storedKeys">Namen der gespeicherten Keys (<see cref="Contracts.SecretNames"/>).</param>
    public static ImportPreview Preview(WhisperLoomSettings current, SyncDocument file, PolicySettings policy, IReadOnlyCollection<string> storedKeys)
    {
        var warnings = new List<string>();
        var importWarnings = new List<ImportWarning>();
        if (file.Secrets.Count > 0 || file.Policy is not null)
        {
            const string text = "Keys und Richtlinie (secrets, policy) übernimmt nur „WhisperLoom provision“; hier ignoriert.";
            warnings.Add(text);
            if (file.Secrets.Count > 0)
            {
                importWarnings.Add(new ImportWarning(ImportWarningKind.SecretsIgnored, text));
            }
            if (file.Policy is not null)
            {
                importWarnings.Add(new ImportWarning(ImportWarningKind.PolicyIgnored, text));
            }
        }
        // Gerätebezogene Ziele, die keine fremde Datei setzen darf: Vokabular-Datei und die Ollama-Adresse (lokale
        // Textverbesserung, ohne Key, aber mit Diktattext). „local“ liest die App ohne Rücksicht auf Groß-/Kleinschreibung.
        var settings = (JsonObject)file.Settings.DeepClone();
        (settings["stt"] as JsonObject)?.Remove("vocabularyFile");
        DeviceLocal.Strip(settings); // X-10: der lokale Wert bleibt
        // W2: eigene Whisper-Dateien und lokale Server sind gerätebezogen (Pfad bzw. Ziel für Diktattext).
        (settings["offline"] as JsonObject)?.Remove("customModels");
        if (settings[LocalSection] is JsonObject local)
        {
            RemoveIgnoringCase(local, "ollamaUrl");
            // Hängt vom Grafikspeicher dieses Rechners ab (Todo 01a1ca1a-2b3b).
            RemoveIgnoringCase(local, "ollamaMaxContext");
            RemoveIgnoringCase(local, "servers");
            RemoveIgnoringCase(local, "textServer");
        }
        // management.* ist Gerätezustand: nie importiert.
        if (RemoveIgnoringCase(settings, ManagedPaths.ManagementSection))
        {
            const string text = "management (Firmen-Anbindung) übernimmt kein Import; hier ignoriert.";
            warnings.Add(text);
            importWarnings.Add(new ImportWarning(ImportWarningKind.ManagementIgnored, text));
        }
        var currentTree = Tree(current);
        var enterDisabled = ImportProfiles.DisableNewEnter(settings, currentTree);
        if (ImportProfiles.DisableNewGlobalEnter(settings, currentTree))
        {
            enterDisabled.Add("output.pressEnter");
        }
        // Vertrag Nachtrag V2: kein automatisches Aktivieren neuer oder geänderter eigener Modi (nur hier, nicht im Provisioning).
        var modeWarnings = new List<CustomModeWarning>();
        var customModeChanges = ImportCustomModes.Guard(settings, current, currentTree, warnings, modeWarnings);
        var merge = Merge(current, file with { Settings = settings }, policy, policy.IsLocked, warnings);
        if (!policy.IsLocked(SyncValidator.ProxyUrlPath) && SyncValidator.ProxyUrlError(currentTree, settings) is { } proxyError)
        {
            merge = merge with { Settings = null, Errors = [.. merge.Errors, proxyError] };
        }
        var preview = merge with
        {
            EnterDisabled = enterDisabled, CustomModeChanges = customModeChanges, CustomModeWarnings = [.. modeWarnings, .. merge.CustomModeWarnings],
            ImportWarnings = importWarnings,
        };
        if (preview.Settings is null)
        {
            return preview with { EnterDisabled = [] }; // nichts übernommen, also auch nichts ausgeschaltet
        }
        ManagedDefaults.TrackOverrides(preview.Settings, policy);
        var drops = KeyRoutes.Dropped(current, preview.Settings, storedKeys);
        // Einen von IT festgelegten Key löscht kein Import (wie „key delete“): dann lieber gar nicht übernehmen.
        var locked = drops.Where(d => policy.IsLocked("secrets." + d.Name))
            .Select(d => $"secrets.{d.Name}: von IT festgelegter Key ginge an {d.Target}").ToList();
        return locked.Count > 0
            ? preview with { Settings = null, Errors = [.. preview.Errors, .. locked], EnterDisabled = [] }
            : preview with
            {
                DroppedKeys = drops, DictationTargets = KeyRoutes.NewDictationTargets(current, preview.Settings),
                KeptAddresses = KeyRoutes.KeptAddresses(current, preview.Settings),
            };
    }

    /// <summary>
    /// Eigene Änderungen aus dem Einstellungsfenster unter der Richtlinie: gesperrte Felder bleiben, fester Verlauf gilt,
    /// Verstöße sind Fehler. Ohne die Schutzregeln von <see cref="Preview"/> für fremde Dateien.
    /// </summary>
    /// <remarks>Weicht ein Vorgabe-Pfad danach von der Firmenvorgabe ab, steht er in <c>management.overrides</c>.</remarks>
    public static ImportPreview ApplyPolicy(WhisperLoomSettings current, WhisperLoomSettings edited, PolicySettings policy)
    {
        var preview = Merge(current, SyncDocument.Parse(SettingsJson.Serialize(edited), checkFieldNames: false), policy, policy.IsLocked, []);
        if (preview.Settings is not null)
        {
            ManagedDefaults.TrackOverrides(preview.Settings, policy);
        }
        return preview;
    }

    /// <summary>
    /// Key-Namen (<c>custom:&lt;id&gt;</c>) der eigenen Anbieter in einer Datei: Der Aufrufer prüft sie zusätzlich zu den
    /// aktuellen Einträgen auf gespeicherte Keys, damit ein verwaister Key nie an einen neu importierten Eintrag gleicher
    /// ID geht (Prüfrunde 1 K-1).
    /// </summary>
    public static IReadOnlyList<string> ProviderKeyNames(SyncDocument file) =>
        file.Settings["providers"] is JsonObject providers && providers["custom"] is JsonArray custom
            ? [.. custom.OfType<JsonObject>().Select(e => e["id"] is JsonValue v && v.TryGetValue<string>(out var id) ? ProvidersSettings.CustomPrefix + id : "")
                .Where(Contracts.SecretNames.IsProviderKey).Distinct(StringComparer.Ordinal)]
            : [];

    /// <summary>Entfernt alle Schreibweisen von <paramref name="name"/>; true, wenn es eine gab.</summary>
    internal static bool RemoveIgnoringCase(JsonObject o, string name)
    {
        var names = o.Select(p => p.Key).Where(k => k.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        foreach (var n in names)
        {
            o.Remove(n);
        }
        return names.Count > 0;
    }

    /// <summary>Gemeinsamer Teil von Import und Provisioning.</summary>
    internal static ImportPreview Merge(WhisperLoomSettings current, SyncDocument file, PolicySettings policy, Func<string, bool> locked, List<string> warnings)
    {
        var before = Tree(current);
        var after = (JsonObject)before.DeepClone();
        var skipped = new List<string>();
        var incoming = (JsonObject)file.Settings.DeepClone();
        incoming.Remove("schemaVersion");
        SyncTree.Merge(after, incoming, "", locked, skipped);
        // TD-A4: erst hier ist der wirksame Anbieter bekannt (Teil-Dateien ohne providerId → Anbieter des Geräts).
        var retired = RetiredModels.ApplyFull(after);

        WhisperLoomSettings merged;
        try
        {
            merged = SettingsJson.Deserialize(after.ToJsonString());
        }
        catch (JsonException e)
        {
            // Pfad aus der Meldung von System.Text.Json (z. B. "$.history.size"), ohne den Wert.
            return new ImportPreview(null, [], [$"Falscher Typ bei {e.Path ?? "?"}"], warnings);
        }
        policy.Enforce(merged);
        List<CustomModeWarning> missing = [.. UnlockWarning(current, merged, warnings),
            .. DropMissingActive(merged, current, ImportCustomModes.BringsActive(file.Settings), warnings)];
        var errors = new List<string>(SyncValidator.Validate(merged));
        errors.AddRange(policy.Violations(merged));

        var changes = Diff(before, Tree(merged));
        var oldLeaves = SyncTree.Leaves(before);
        var newLeaves = SyncTree.Leaves(incoming);
        changes.AddRange(skipped.Where(p => !IsAndroid(p)).Select(p =>
            Change(p, oldLeaves.GetValueOrDefault(p), newLeaves.GetValueOrDefault(p), locked: true, expected: ManagedPaths.Find(before, p))));
        changes.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
        return new ImportPreview(errors.Count == 0 ? merged : null, changes, errors, warnings) { RetiredModels = retired, CustomModeWarnings = missing };
    }

    /// <summary>
    /// Vertrag Nachtrag V8: Ein Import darf die Freischaltung mitbringen; schaltet er sie ein, warnt die Vorschau eigens
    /// (nicht nur als Feldänderung). Gilt für Import und Provisioning (beide über <see cref="Merge"/>).
    /// </summary>
    private static List<CustomModeWarning> UnlockWarning(WhisperLoomSettings current, WhisperLoomSettings merged, List<string> warnings)
    {
        if (current.Refine.PromptEnabled || !merged.Refine.PromptEnabled)
        {
            return [];
        }
        const string text = "Dieser Import schaltet ‚Nach Anweisung‘ frei.";
        warnings.Add(text);
        return [new CustomModeWarning(CustomModeWarningKind.UnlockEnabled, "", text)];
    }

    /// <summary>
    /// Vertrag Nachtrag V6 (G1, WD-FIXES): Entfernt eine Datei ohne eigenes <c>refine.customActive</c> den bisher aktiven
    /// eigenen Modus (Firmenvorgabe mit eigenen Modi, Sync), gilt „kein eigener Modus“ — mit Warnung, die den Namen des
    /// entfernten Modus nennt, statt die ganze Datei abzulehnen. Bringt die Datei selbst ein <c>customActive</c> auf eine
    /// fehlende ID mit, bleibt der Wert: der Validator lehnt die Datei ab. Gilt für Import und Provisioning (beide über
    /// <see cref="Merge"/>).
    /// Nachtrag V9 (F11) und FOLGE-IMPORT-V6: Ist nach dem Import „kein eigener Modus“ aktiv — weil die Datei
    /// <c>customActive:""</c> mitbringt oder der V2-Schutz auf <c>""</c> zurückfiel — und war vorher ein eigener Modus aktiv,
    /// warnt der Import hier genau einmal mit dessen Namen (eine Stelle für jeden Import, der den aktiven Modus beendet):
    /// fehlt der Modus danach, als V6 („nicht vorhanden“), bleibt er in der Datei, als V9 („beendet“).
    /// </summary>
    private static List<CustomModeWarning> DropMissingActive(WhisperLoomSettings merged, WhisperLoomSettings current, bool bringsActive, List<string> warnings)
    {
        var id = merged.Refine.CustomActive;
        var kind = CustomModeWarningKind.ActiveMissing;
        if (id.Length > 0)
        {
            if (bringsActive || CustomModeRules.Find(merged.Refine, id) is not null)
            {
                return [];
            }
            merged.Refine.CustomActive = "";
        }
        else if (current.Refine.CustomActive is { Length: > 0 } previous
            && (bringsActive || CustomModeRules.Find(merged.Refine, previous) is null))
        {
            id = previous;
            if (CustomModeRules.Find(merged.Refine, previous) is not null)
            {
                kind = CustomModeWarningKind.ActiveEnded;
            }
        }
        else
        {
            return [];
        }
        var shown = ImportCustomModes.RemovedName(current.Refine, id);
        var text = kind == CustomModeWarningKind.ActiveEnded ? ImportCustomModes.ActiveEndedText(shown) : ImportCustomModes.ActiveMissingText(shown);
        warnings.Add(text);
        return [new CustomModeWarning(kind, shown, text)];
    }

    /// <summary>Höchstlänge einer fremden ID in der Import-Vorschau (Runde 2, Detail).</summary>
    internal const int ShownIdMax = 64;

    /// <summary>
    /// Die ID stammt aus der fremden Datei: ohne Steuer- und Formatzeichen (<see cref="Text.VisibleText.OneLine"/>) und höchstens
    /// <paramref name="max"/> Zeichen, danach „…“ — so bringt eine Datei keinen beliebig langen Text in die Vorschau.
    /// </summary>
    internal static string ShownId(string id, int max = ShownIdMax) => Shorten(Text.VisibleText.OneLine(id), max);

    /// <summary>Höchstens <paramref name="max"/> Zeichen, danach „…“; trennt kein Surrogat-Paar.</summary>
    internal static string Shorten(string text, int max)
    {
        if (text.Length <= max)
        {
            return text;
        }
        var cut = char.IsHighSurrogate(text[max - 1]) ? max - 1 : max;
        return text[..cut] + "…";
    }

    /// <summary>
    /// Name aus einer fremden Datei für die Anzeige (<see cref="ShownId"/>); bleibt davon nichts übrig, <paramref name="fallback"/>
    /// (ID des Modus, Prozess des Profils).
    /// </summary>
    internal static string ShownName(string name, string fallback) => ShownId(name) is { Length: > 0 } shown ? shown : ShownId(fallback);

    /// <summary>Geänderte Blätter (ohne den Abschnitt <c>android</c>), sortiert nach Pfad.</summary>
    internal static List<SettingsChange> Diff(JsonObject before, JsonObject after)
    {
        var a = SyncTree.Leaves(before);
        var b = SyncTree.Leaves(after);
        var changes = new List<SettingsChange>();
        foreach (var path in a.Keys.Union(b.Keys).Where(p => !IsAndroid(p)))
        {
            var hasOld = a.TryGetValue(path, out var oldValue);
            var hasNew = b.TryGetValue(path, out var newValue);
            // Leeres Objekt ↔ Objekt mit Inhalt erscheint nur über die neuen Blätter.
            if ((!hasOld && newValue is JsonObject { Count: 0 }) || (!hasNew && oldValue is JsonObject { Count: 0 }))
            {
                continue;
            }
            if (!JsonNode.DeepEquals(oldValue, newValue))
            {
                changes.Add(Change(path, oldValue, newValue, locked: false));
            }
        }
        return changes;
    }

    /// <summary>
    /// Zeile der Änderungsliste (stdout von <c>import</c>, Vorschau im Fenster). Eine Proxy- oder Server-Adresse steht dort ohne
    /// Nutzer und Passwort (FIX-PROXY P3), ein falscher Typ nur als „…“. Den Feldnamen liest die App ohne Rücksicht auf
    /// Groß-/Kleinschreibung. Ändern sich nur die Zugangsdaten, sehen beide Seiten gleich aus
    /// (<see cref="SettingsChange.HiddenDiffers"/>).
    /// </summary>
    /// <param name="expected">
    /// Was an <paramref name="path"/> steht: Bringt die Datei statt eines Abschnitts oder einer Liste etwas anderes, zeigt eine gesperrte
    /// Zeile nur „…“. Eine Adresse stünde sonst samt Zugangsdaten da. Ohne Sperre gibt es dann meist keine Liste, sondern einen Fehler.
    /// </param>
    private static SettingsChange Change(string path, JsonNode? old, JsonNode? incoming, bool locked, JsonNode? expected = null)
    {
        expected ??= OptionalSections.Contains(path) ? new JsonObject() : null;
        if (ObjectLists.Contains(path) && incoming is JsonArray entries)
        {
            incoming = new JsonArray([.. entries.Select(e => e is JsonObject ? e.DeepClone() : JsonValue.Create("***"))]);
        }
        var isProxyUrl = path.Equals(SyncValidator.ProxyUrlPath, StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith(SyncValidator.ProxyUrlPath + ".", StringComparison.OrdinalIgnoreCase);
        var isServerUrl = path.Split('.').Contains(SyncTree.ServerUrlField, StringComparer.OrdinalIgnoreCase);
        Func<string, string>? shorten = isProxyUrl ? ProxyAddress.WithoutCredentials : isServerUrl ? ServerUrlCheck.WithoutCredentials : null;
        var (shownOld, shownNew) = shorten is null ? SyncTree.Show(old, incoming) : (ShownUrl(old, shorten), ShownUrl(incoming, shorten));
        shownNew = (expected, incoming) is (_, null) or (JsonObject, JsonObject) or (JsonArray, JsonArray) or (not (JsonObject or JsonArray), _) ? shownNew : "…";
        return new SettingsChange(path, shownOld, shownNew, locked, shownOld is not null && shownOld == shownNew);
    }

    private static string? ShownUrl(JsonNode? value, Func<string, string> shorten) => value switch
    {
        null => null,
        JsonValue v when v.TryGetValue<string>(out var url) => JsonValue.Create(shorten(url)).ToJsonString(),
        _ => "…",
    };

    internal static JsonObject Tree(WhisperLoomSettings s) => JsonNode.Parse(SettingsJson.Serialize(s))!.AsObject();

    private static bool IsAndroid(string path) =>
        path == SyncDocument.AndroidSection || path.StartsWith(SyncDocument.AndroidSection + ".", StringComparison.Ordinal);
}

/// <summary>
/// Export im Format v1: die ganzen Einstellungen samt <c>desktop</c>/<c>android</c>, nie Keys, Richtlinie, Vokabular-Pfad,
/// <c>management</c> (Firmen-Anbindung) und gerätebezogene Listen (<c>offline.customModels</c>, <c>local.servers</c>).
/// </summary>
public static class SyncExport
{
    public static string ToJson(WhisperLoomSettings settings)
    {
        var tree = SyncImport.Tree(settings);
        // Keys stehen nie in settings.json; falls doch jemand den Abschnitt von Hand eingetragen hat: nicht exportieren.
        tree.Remove(SyncDocument.SecretsSection);
        tree.Remove(SyncDocument.PolicySection);
        (tree["stt"] as JsonObject)?.Remove("vocabularyFile");
        SyncImport.RemoveIgnoringCase(tree, ManagedPaths.ManagementSection);
        DeviceLocal.Strip(tree); // X-10: gilt nur für dieses Gerät
        (tree["offline"] as JsonObject)?.Remove("customModels");
        foreach (var local in tree.Where(p => p.Key.Equals("local", StringComparison.OrdinalIgnoreCase)).Select(p => p.Value).OfType<JsonObject>())
        {
            SyncImport.RemoveIgnoringCase(local, "servers");
            SyncImport.RemoveIgnoringCase(local, "textServer");
        }
        return tree.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }
}
