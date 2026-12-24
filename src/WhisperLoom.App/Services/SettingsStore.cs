using System.Text.Json;
using System.Text.Json.Nodes;
using WhisperLoom.Core.Contracts.Settings;
using WhisperLoom.Core.Settings;

namespace WhisperLoom.App.Services;

/// <summary>
/// Desktop-eigene Einstellungen. Sie stehen in settings.json im Abschnitt <c>desktop</c> der obersten Ebene
/// (<see cref="WhisperLoomSettings.Extra"/>), damit der Core-Vertrag unverändert bleibt.
/// </summary>
public sealed class DesktopSettings
{
    public const string SectionName = "desktop";

    public const double DefaultStageFontSize = 32;

    /// <summary>"" = nach OS-Sprache, sonst "de" oder "en".</summary>
    public string UiLanguage { get; set; } = "";

    /// <summary>"clipboard" (Standard). Einfügen und Tippen kommen in Phase 3.</summary>
    public string Output { get; set; } = "clipboard";

    /// <summary>Name des Mikrofons; "" = Standardgerät.</summary>
    public string Microphone { get; set; } = "";

    public double StageFontSize { get; set; } = DefaultStageFontSize;

    /// <summary>Bühne „Dunkel für Beamer“ (UX-3, Entscheidung 19): false = folgt dem System; Hochkontrast gewinnt immer.</summary>
    public bool StageDark { get; set; }

    /// <summary>"system" | "off" | "manual".</summary>
    public string ProxyMode { get; set; } = "system";

    /// <summary>Nur bei <see cref="ProxyMode"/> "manual", z. B. http://proxy:3128.</summary>
    public string ProxyUrl { get; set; } = "";

    /// <summary>Windows: globale Tastenkürzel an.</summary>
    public bool HotkeysEnabled { get; set; } = true;

    /// <summary>Windows: Halten-Kombi (Aufnahme, solange gedrückt), z. B. "Ctrl+Win".</summary>
    public string HotkeyHold { get; set; } = "Ctrl+Win";

    /// <summary>Windows: Umschalt-Kombi (Overlay; zweiter Druck = Senden).</summary>
    public string HotkeyToggle { get; set; } = "Ctrl+Space";

    /// <summary>Windows: Kombi für die nächste Stufe.</summary>
    public string HotkeyStage { get; set; } = "Ctrl+Alt+Space";

    /// <summary>Windows, Diktat per Tastenkürzel: "paste" (einfügen), "type" (direkt tippen) oder "clipboard" (nur Zwischenablage).</summary>
    public string InsertMode { get; set; } = "paste";

    /// <summary>Windows: letztes Diktat erneut ins Vordergrundfenster einfügen (WLD-P5b).</summary>
    public string HotkeyReinsert { get; set; } = "Ctrl+Alt+Shift+V";

    /// <summary>Update-Kanal (W3-CHAN): "stable" (Standard), "beta" oder "test"; Unbekanntes gilt als "stable".</summary>
    public string UpdateChannel { get; set; } = "stable";

    /// <summary>W3-CHAN: Die automatische Prüfung bietet auch Vorabversionen des Kanals an; Standard aus (nur stabile).</summary>
    public bool UpdatePrereleaseAuto { get; set; }

    /// <summary>App-Profile (WLD-P5b): Stufe, Ausgabemodus und Enter je Zielprogramm; Reihenfolge = Vorrang unter gleich genauen.</summary>
    public List<Features.Profiles.AppProfile> Profiles { get; set; } = [];

    /// <summary>
    /// Zuletzt gesehene Version der Einstiegs-Tour (WD-TOUR, <c>Views.Tour.TourCatalog.Version</c>); 0 = nie gesehen
    /// (auch: Datei einer älteren Version ohne das Feld). Steht im Abschnitt <c>desktop</c>, den Android nur durchreicht.
    /// </summary>
    public int TourSeenVersion { get; set; }

    /// <summary>Unbekannte Felder (neuere Version, Sync von Android) bleiben beim Speichern erhalten.</summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Liest und schreibt settings.json im Datenordner. Fehlt die Datei, gelten die Standardwerte.</summary>
public sealed class SettingsStore
{
    internal static readonly JsonSerializerOptions DesktopJson = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly Secrets.KeyLock _keys;

    public SettingsStore(string dataDir)
        : this(dataDir, new Secrets.KeyLock(dataDir))
    {
    }

    /// <param name="keys">Sperre der App: Ließ sie sich beim Start nicht schreiben, weiß nur dieses Objekt davon.</param>
    internal SettingsStore(string dataDir, Secrets.KeyLock keys)
    {
        FilePath = Path.Combine(dataDir, "settings.json");
        _keys = keys;
    }

    public string FilePath { get; }

    /// <summary>Nach dem Verlust aller Einstellungen hat der Nutzer das Ziel der Erkennung noch nicht bestätigt (<see cref="Secrets.KeyLock"/>).</summary>
    internal bool EngineLocked => _keys.Holds(Core.Contracts.SecretNames.Stt);

    /// <summary>Holt vor dem nächsten Speichern die Kopie der kaputten Datei nach (<see cref="SettingsRecovery"/>); null = nichts offen.</summary>
    internal Action? BeforeReplace { get; set; }

    /// <summary>
    /// Ohne gewählte Erkennung gilt „online“: der Desktop hat keinen Einrichtungs-Bildschirm wie Android, und die lokale
    /// Erkennung kommt erst mit Phase 4. Sonst bliebe jedes Diktat bei „nicht eingerichtet“ stehen.
    /// </summary>
    /// <exception cref="JsonException">Datei ist kein gültiges JSON, oder ein Feld steht doppelt bzw. ein Text ist unvollständig.</exception>
    /// <exception cref="UnauthorizedAccessException">Kein Zugriff auf Datei oder Datenordner.</exception>
    public WhisperLoomSettings Load() => Complete(DataFile.ReadOrNull(FilePath), EngineLocked);

    /// <summary>Einstellungen aus dem Dateiinhalt samt Umstellungen; null = keine Datei.</summary>
    /// <param name="locked"><see cref="EngineLocked"/>: Die Erkennung bleibt ungewählt.</param>
    internal static WhisperLoomSettings Complete(string? json, bool locked)
    {
        try
        {
            return Migrate(json is null ? new WhisperLoomSettings() : Read(json), locked);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            // So meldet JsonNode ein doppeltes Feld bzw. ein halbes Zeichenpaar (\ud800). Alle Aufrufer fangen JsonException.
            throw new JsonException("settings.json ist nicht lesbar: doppeltes Feld oder unvollständiges Zeichen", e);
        }
    }

    private static WhisperLoomSettings Migrate(WhisperLoomSettings settings, bool locked)
    {
        settings.Engine ??= locked ? null : "online";
        // W2-SEL: „Markierung umschreiben“ geht in „Markierung verarbeiten“ auf (desktop.hotkeyRewrite → selection.hotkeyCombo).
        Features.Selection.SelectionMigration.Apply(settings, combo => Platform.Windows.Input.Hotkey.Parse(combo) is not null);
        return settings;
    }

    /// <summary>TD-A4: abgeschaltete OpenAI-Modelle gehen beim Laden auf den Nachfolger (idempotent, <see cref="RetiredModels"/>).</summary>
    internal static WhisperLoomSettings Read(string json)
    {
        if (JsonNode.Parse(json) is not JsonObject root) return SettingsJson.Deserialize(json);
        RetiredModels.ApplyFull(root);
        return SettingsJson.Deserialize(root.ToJsonString());
    }

    /// <exception cref="IOException">Nicht geschrieben; auch, wenn sich die Kopie der kaputten Datei oder die Sperre der Keys nicht anlegen
    /// lässt: Die alte Datei ist dann noch die einzige Spur.</exception>
    /// <exception cref="UnauthorizedAccessException">Kein Schreibrecht.</exception>
    public void Save(WhisperLoomSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        BeforeReplace?.Invoke();
        BeforeReplace = null;
        _keys.Settle();
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, SettingsJson.Serialize(settings));
        File.Move(tmp, FilePath, overwrite: true);
    }

    public static DesktopSettings Desktop(WhisperLoomSettings settings)
    {
        if (settings.Extra is null || !settings.Extra.TryGetValue(DesktopSettings.SectionName, out var element))
        {
            return new DesktopSettings();
        }
        DesktopSettings? desktop;
        try
        {
            desktop = element.Deserialize<DesktopSettings>(DesktopJson);
        }
        catch (JsonException)
        {
            // Nur das unlesbare Feld fällt auf den Standard. Sonst gälte wegen einer falschen Schriftgröße der System-Proxy.
            desktop = DesktopSection.Split(element).Readable.Deserialize<DesktopSettings>(DesktopJson);
        }
        desktop ??= new DesktopSettings();
        desktop.Profiles = Features.Profiles.AppProfiles.Clean(desktop.Profiles);
        if (!double.IsFinite(desktop.StageFontSize))
        {
            desktop.StageFontSize = DesktopSettings.DefaultStageFontSize; // 1e999: lesbar, aber SetDesktop könnte es nicht schreiben
        }
        return desktop;
    }

    public static void SetDesktop(WhisperLoomSettings settings, DesktopSettings desktop)
    {
        settings.Extra ??= [];
        settings.Extra[DesktopSettings.SectionName] = JsonSerializer.SerializeToElement(desktop, DesktopJson);
    }
}
