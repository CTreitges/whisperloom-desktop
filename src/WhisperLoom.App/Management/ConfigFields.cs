using System.Text.Json;
using System.Text.Json.Nodes;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Management;

/// <summary>
/// Positivliste des Firmen-Abgleichs (Sicherheits-Audit 2026-12-09, F3): Aus <c>settings</c> von <c>GET /api/v1/config</c>
/// übernimmt die App nur diese Felder. Das sind die Einstellungen aus dem Katalog des Servers
/// (<c>server/whisperloom_server/katalog.py</c>, ohne <c>policy.*</c>; ein Test hält beide Listen gleich) und die eigenen
/// Anbieter <c>providers.custom</c>, an deren Adressen verteilte Keys gebunden sind. Alles andere bleibt, wie es auf dem
/// Gerät ist: gerätebezogene Ziele (<c>stt.vocabularyFile</c>, <c>offline.customModels</c>, Abschnitt <c>local</c>),
/// eigene Modi samt Aktivierung, App-Profile, Update-Kanal und unbekannte Abschnitte. Ein gekaperter Server läse sonst
/// über die Vokabel-Datei lokale Textdateien aus. <c>provision &lt;datei&gt;</c> (IT am Gerät) ist nicht betroffen.
/// </summary>
internal static class ConfigFields
{
    /// <summary>Erlaubte Pfade, Reihenfolge wie im Katalog des Servers: Feld der obersten Ebene oder <c>abschnitt.feld</c>.</summary>
    public static readonly IReadOnlyList<string> Allowed =
    [
        // Allgemein
        "desktop.uiLanguage", "language", "engine", "management.allowLeave",
        // Erkennung
        "stt.providerId", "stt.baseUrl", "stt.model", "stt.vocabulary",
        "sttFallback.enabled", "sttFallback.providerId", "sttFallback.baseUrl", "sttFallback.model",
        // Textverbesserung
        "refine.stage", "refine.promptEnabled", "refine.polishCleanup", "refine.summarizeForm",
        "refine.paragraphsPolish", "refine.paragraphsBeautify",
        "llm.providerId", "llm.baseUrl", "llm.model",
        "llmFallback.enabled", "llmFallback.providerId", "llmFallback.baseUrl", "llmFallback.model",
        // Text-Regeln
        "polish.removeFillers", "polish.autoCapitalize", "polish.trailingSpace", "polish.customFillers",
        // Offline
        "offline.model", "offline.accurate", "offline.refine",
        // Ausgabe
        "desktop.insertMode", "output.alwaysCopy", "output.pressEnter", "selection.floatingButton", "selection.ctrlRightClick",
        // Verlauf
        "history.enabled", "history.size",
        // Tastenkürzel
        "desktop.hotkeysEnabled", "desktop.hotkeyHold", "desktop.hotkeyToggle", "desktop.hotkeyStage",
        "desktop.hotkeyReinsert", "desktop.hotkeyRewrite", "selection.hotkeyCombo",
        // Netzwerk
        "desktop.proxyMode", "desktop.proxyUrl",
        // Nicht im Katalog: eigene Anbieter, die die Firma mitgibt (Key-Bindung W2-FIX K-1).
        "providers.custom",
    ];

    /// <summary>Abschnitt → erlaubte Felder; <c>""</c> = Felder der obersten Ebene. Ein Name mit Punkt trifft so nie einen Pfad.</summary>
    private static readonly ILookup<string, string> Fields = Allowed.ToLookup(
        p => p.Contains('.', StringComparison.Ordinal) ? p[..p.IndexOf('.', StringComparison.Ordinal)] : "",
        p => p[(p.IndexOf('.', StringComparison.Ordinal) + 1)..],
        StringComparer.Ordinal);

    /// <summary>
    /// Entfernt aus <paramref name="settings"/> alles, was nicht auf der Liste steht, und nennt die entfernten Pfade: je
    /// entferntem Feld bzw. ganzem Abschnitt einer. Namen zählen exakt; zweite Schreibweisen und Namen mit Punkt hat
    /// <see cref="SyncDocument.Parse(string)"/> vorher abgewiesen. Ein erlaubter Abschnitt, der kein Objekt ist, geht ganz;
    /// ein erlaubtes Feld in <c>desktop</c> mit falschem Typ geht ebenfalls (<see cref="WrongKind"/>). Bleibt von einem
    /// Abschnitt nichts übrig, geht er mit: Ein leeres Objekt zählte sonst als Wert für den ganzen Abschnitt und
    /// <c>lockSettings: true</c> bzw. eine Stufe auf dem Abschnitt träfe alle seine Felder auf dem Gerät.
    /// Die Pfade stammen vom Server: nur zählen, nie ungekürzt anzeigen oder loggen.
    /// </summary>
    public static IReadOnlyList<string> Strip(JsonObject settings)
    {
        var stripped = new List<string>();
        foreach (var (name, value) in settings.ToList())
        {
            if (name == "schemaVersion" || Fields[""].Contains(name, StringComparer.Ordinal))
            {
                continue;
            }
            if (value is JsonObject section && name.Length > 0 && Fields.Contains(name))
            {
                var allowed = Fields[name];
                foreach (var field in section.Where(p => !allowed.Contains(p.Key, StringComparer.Ordinal) || WrongKind(name, p.Key, p.Value))
                    .Select(p => p.Key).ToList())
                {
                    section.Remove(field);
                    stripped.Add(name + "." + field);
                    if (section.Count == 0)
                    {
                        settings.Remove(name);
                    }
                }
            }
            else
            {
                settings.Remove(name);
                stripped.Add(name);
            }
        }
        return stripped;
    }

    /// <summary>
    /// Welche Felder der Liste nennen die Fehlermeldungen (<c>desktop.proxyUrl: …</c>)? Fürs Log: Der Text dahinter kann den Wert
    /// enthalten, andere Pfade stammen vom Server; beides bleibt weg.
    /// </summary>
    public static IEnumerable<string> NamedIn(IReadOnlyList<string> errors) =>
        Allowed.Where(p => errors.Any(e => e.StartsWith(p + ":", StringComparison.Ordinal)));

    /// <summary>
    /// Den Abschnitt <c>desktop</c> typisiert der Core nicht; die App liest ihn als Ganzes und fällt bei einem falschen Typ
    /// für alle Felder auf Standardwerte zurück (<c>SettingsStore.Desktop</c>). Ein erlaubtes Feld bleibt deshalb nur mit dem
    /// Typ stehen, den die App erwartet: Text, beim Schalter <c>hotkeysEnabled</c> wahr/falsch. In den typisierten
    /// Abschnitten lehnt der Binder einen falschen Typ wie bisher mit der ganzen Antwort ab.
    /// </summary>
    private static bool WrongKind(string section, string field, JsonNode? value)
    {
        if (section != SyncDocument.DesktopSection)
        {
            return false;
        }
        var kind = value?.GetValueKind();
        return field == "hotkeysEnabled" ? kind is not (JsonValueKind.True or JsonValueKind.False) : kind is not JsonValueKind.String;
    }
}
