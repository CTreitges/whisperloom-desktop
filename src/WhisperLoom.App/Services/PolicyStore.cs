using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Services;

/// <summary>
/// policy.json im Datenordner: die Richtlinie der IT aus <c>WhisperLoom provision</c> bzw. vom Firmen-Server. Getrennt von
/// settings.json, damit Import, Export und das Einstellungsfenster sie nie überschreiben. Fehlt die Datei, gilt keine
/// Richtlinie. Dazu <c>policy-fixed.json</c> (W2-ENR): die Werte der festen Pfade zum Zeitpunkt des Provisionings bzw.
/// Abgleichs. <see cref="EnforceFixed"/> setzt sie beim Start und Neuladen wieder ein, damit eine lokal geänderte
/// settings.json Fest nicht aushebelt (fail-closed, auch offline).
/// </summary>
public sealed class PolicyStore(string dataDir)
{
    public string FilePath { get; } = Path.Combine(dataDir, "policy.json");

    /// <summary>Werte der festen Pfade: Blatt-Pfad → Wert.</summary>
    public string FixedPath { get; } = Path.Combine(dataDir, "policy-fixed.json");

    /// <summary>
    /// Ergebnis von <see cref="EnforceFixed"/>: Es gibt feste Pfade, aber ihre Datei fehlt, ist unlesbar oder enthält einen Wert, mit dem
    /// sich die Einstellungen nicht lesen lassen. Dann stehen die übrigen Werte trotzdem in den Einstellungen, für den Start.
    /// </summary>
    public const int FileUnreadable = -1;

    /// <summary>
    /// Ergebnis von <see cref="EnforceFixed"/>: Zu mindestens einem festen Pfad fehlt der Wert, oder einer in <c>desktop</c> ist unlesbar.
    /// Die übrigen gelten.
    /// </summary>
    public const int ValueUnreadable = -2;

    /// <summary>Ein Pfad doppelt: Welcher Wert gemeint war, ist offen. <see cref="JsonObject"/> würfe erst beim ersten Zugriff.</summary>
    private static readonly JsonDocumentOptions Strict = new() { AllowDuplicateProperties = false };

    /// <summary>So lange wartet <see cref="WaitForFixedAsync"/> höchstens.</summary>
    private static readonly TimeSpan FixedWait = TimeSpan.FromSeconds(1);

    /// <exception cref="JsonException">Datei ist kein gültiges JSON.</exception>
    /// <exception cref="UnauthorizedAccessException">Kein Zugriff auf Datei oder Datenordner.</exception>
    public PolicySettings Load() => DataFile.ReadOrNull(FilePath) is { } json ? PolicyJson.Deserialize(json) : PolicySettings.None;

    public void Save(PolicySettings policy) => Write(FilePath, PolicyJson.Serialize(policy));

    /// <summary>Richtlinie speichern und die Werte ihrer festen Pfade aus <paramref name="settings"/> festhalten.</summary>
    public void Save(PolicySettings policy, WhisperLoomSettings settings)
    {
        Save(policy);
        var fixedValues = new JsonObject();
        foreach (var (path, value) in SettingsMerge.Leaves(SettingsMerge.ToJson(settings)))
        {
            // Ein unlesbarer Wert in desktop wird nicht fest: Er käme sonst bei jedem Start zurück.
            if (policy.IsLocked(path) && !DesktopSection.IsBroken(path, value))
            {
                fixedValues[path] = value?.DeepClone();
            }
        }
        Write(FixedPath, fixedValues.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    /// <summary>Richtlinie und festgehaltene Werte entfernen (Firma verlassen); fehlende Dateien sind kein Fehler.</summary>
    public void Clear()
    {
        File.Delete(FilePath);
        File.Delete(FixedPath);
    }

    /// <summary>
    /// Setzt die festgehaltenen Werte der Pfade, die <paramref name="policy"/> noch sperrt, in eine Kopie von
    /// <paramref name="settings"/>. Ohne Datei bleibt alles, wie es ist.
    /// </summary>
    /// <returns>
    /// Einstellungen (dieselbe Instanz, wenn nichts zu korrigieren war), Anzahl korrigierter Pfade (negativ:
    /// <see cref="FileUnreadable"/> oder <see cref="ValueUnreadable"/>) und die festen Pfade, deren abgeschaltetes Modell auf den
    /// Nachfolger ging (TD-A4; policy-fixed.json wird dann neu geschrieben).
    /// </returns>
    public (WhisperLoomSettings Settings, int Changed, IReadOnlyList<string> Retired) EnforceFixed(WhisperLoomSettings settings, PolicySettings policy)
    {
        if (!policy.IsActive)
        {
            return (settings, 0, []);
        }
        if (!File.Exists(FixedPath))
        {
            // W2-FIX N-1: Richtlinie mit Fest-Pfaden, aber Werte gelöscht → wie unlesbar (Log, ETag vergessen). Erzwingen lässt
            // sich ohne die Werte erst wieder nach dem nächsten vollen Abgleich; offline bleibt der lokale Stand.
            return (settings, policy.Locked.Count > 0 ? FileUnreadable : 0, []);
        }
        JsonObject? stored;
        try
        {
            stored = JsonNode.Parse(File.ReadAllText(FixedPath), documentOptions: Strict) as JsonObject;
            _ = stored?.ToJsonString(); // halbe Unicode-Zeichen fallen sonst erst beim Einsetzen auf
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            stored = null;
        }
        if (stored is null)
        {
            return (settings, FileUnreadable, []);
        }
        var tree = SettingsMerge.ToJson(settings);
        var retired = RetireFixed(stored, tree, policy);
        var changed = new List<KeyValuePair<string, JsonNode?>>();
        var broken = false;
        foreach (var (path, value) in stored)
        {
            if (policy.IsLocked(path) && DesktopSection.IsBroken(path, value))
            {
                broken = true;
            }
            else if (policy.IsLocked(path) && !JsonNode.DeepEquals(ManagedPaths.Find(tree, path), value))
            {
                ManagedPaths.Set(tree, path, value);
                changed.Add(new(path, value));
            }
        }
        broken |= MissesValue(tree, stored, policy);
        try
        {
            return (changed.Count == 0 ? settings : SettingsMerge.FromJson(tree), broken ? ValueUnreadable : changed.Count, retired);
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException)
        {
            return (SetReadable(settings, changed), FileUnreadable, retired); // z. B. eine Zahl bei stt.vocabulary
        }
    }

    /// <summary>
    /// Fehlt zu einem festen Pfad, den die Einstellungen kennen, der festgehaltene Wert? Dann gälte still, was in settings.json steht.
    /// Auch nach einem Update, das in einem festen Abschnitt ein neues Feld bringt: Der nächste volle Abgleich hält es fest. Unlesbare
    /// Werte in <c>desktop</c> lässt <see cref="Save(PolicySettings, WhisperLoomSettings)"/> weg, sie zählen deshalb nicht.
    /// </summary>
    private static bool MissesValue(JsonObject tree, JsonObject stored, PolicySettings policy)
    {
        var known = stored.Select(v => v.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (policy.HistoryEnabled is not null)
        {
            known.Add("history.enabled"); // steht in der Richtlinie selbst
        }
        return SettingsMerge.Leaves(tree).Any(leaf => !known.Contains(leaf.Key) && policy.IsLocked(leaf.Key) && !DesktopSection.IsBroken(leaf.Key, leaf.Value));
    }

    /// <summary>Setzt die Werte einzeln ein und lässt die weg, mit denen sich die Einstellungen nicht lesen lassen.</summary>
    private static WhisperLoomSettings SetReadable(WhisperLoomSettings settings, IEnumerable<KeyValuePair<string, JsonNode?>> values)
    {
        foreach (var (path, value) in values)
        {
            var tree = SettingsMerge.ToJson(settings);
            ManagedPaths.Set(tree, path, value);
            try
            {
                settings = SettingsMerge.FromJson(tree);
            }
            catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException) // Letzteres: über 1000 Ebenen tief
            {
                // dieser eine nicht
            }
        }
        return settings;
    }

    /// <summary>
    /// Sperrt ein anderes Programm <c>policy-fixed.json</c> gerade (Virenscanner, Sicherung), liest ein Hintergrund-Thread kurz
    /// weiter, bis sie frei ist oder die Zeit um ist. Sonst kehrt der Aufruf sofort zurück: Eine kaputte oder fehlende Datei heilt
    /// nicht durch Warten. Ob die Werte gelten, sagt danach <see cref="EnforceFixed"/>.
    /// </summary>
    public Task WaitForFixedAsync() => IsFixedBlocked() ? Task.Run(async () =>
    {
        var start = Stopwatch.GetTimestamp();
        do
        {
            await Task.Delay(50).ConfigureAwait(false);
        }
        while (IsFixedBlocked() && Stopwatch.GetElapsedTime(start) < FixedWait);
    }) : Task.CompletedTask;

    private bool IsFixedBlocked()
    {
        try
        {
            DataFile.ReadOrNull(FixedPath);
            return false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>
    /// TD-A4: Ein vor dem Update festgehaltenes abgeschaltetes Modell (policy-fixed.json) geht auf den Nachfolger, mit dem
    /// Anbieter aus dem Stand nach dem Einsetzen der festen Werte; sonst holte <see cref="EnforceFixed"/> es bei jedem Start zurück.
    /// </summary>
    private List<string> RetireFixed(JsonObject stored, JsonObject tree, PolicySettings policy)
    {
        var probe = (JsonObject)tree.DeepClone();
        foreach (var (path, value) in stored)
        {
            if (policy.IsLocked(path)) ManagedPaths.Set(probe, path, value?.DeepClone());
        }
        var retired = RetiredModels.ApplyFull(probe).Where(p => stored.ContainsKey(p) && policy.IsLocked(p)).ToList();
        foreach (var path in retired)
        {
            stored[path] = ManagedPaths.Find(probe, path)?.DeepClone();
        }
        if (retired.Count > 0)
        {
            Write(FixedPath, stored.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        return retired;
    }

    private static void Write(string path, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, content);
        File.Move(tmp, path, overwrite: true);
    }
}
