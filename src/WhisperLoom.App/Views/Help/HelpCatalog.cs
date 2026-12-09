using WhisperLoom.App.Setup;

namespace WhisperLoom.App.Views.Help;

/// <summary>Aufgabe der Übersicht „Was willst du tun?“: Text <c>Help_Task_&lt;Key&gt;</c>, Abschnitt <see cref="Topic"/>.</summary>
public sealed record HelpTask(string Key, string Topic)
{
    public string TextKey => $"Help_Task_{Key}";
}

/// <summary>Ziel von „Einstellung öffnen“: Einstellungsseite (Id aus dem SettingsCatalog) und optional die Zeile (Pfad).</summary>
public sealed record HelpSetting(string Page, string? Path);

/// <summary>Link im Abschnitt (Doku im Repository); Text über <see cref="LabelKey"/>.</summary>
public sealed record HelpLink(string LabelKey, string Url);

/// <summary>
/// Ein Abschnitt der Hilfe. Texte (DE/EN in <c>Localization/*.json</c>): <c>Help_&lt;Id&gt;_Title</c>, <c>_Intro</c> (unter der
/// Illustration), <c>_Body</c> (Zeilen; „## “ = Zwischenüberschrift, „• “ = Aufzählung) und die Bildbeschreibung
/// <c>HelpImg_&lt;Id&gt;</c>. Die Illustration heißt wie der Abschnitt (<c>tools/gen_help_illustrations.py</c>).
/// </summary>
public sealed record HelpTopic(string Id, string Group, string Icon, string Tile, params HelpLink[] Links)
{
    public string TitleKey => $"Help_{Id}_Title";

    public string IntroKey => $"Help_{Id}_Intro";

    public string BodyKey => $"Help_{Id}_Body";

    public string ImageAltKey => $"HelpImg_{Id}";

    public string Illustration => $"avares://WhisperLoom/Assets/Help/illustrations/{Id}.svg";
}

/// <summary>
/// Inhalt der Hilfe (Vorbild Android <c>ui/settings/HelpScreen.kt</c>): Abschnitte in Reihenfolge der Seitenleiste, Gruppen,
/// und welcher Abschnitt zu welcher Einstellungsseite bzw. welchem Schritt des Assistenten gehört („?“ und F1).
/// <c>HelpCatalogTest</c> prüft Texte, Bilder und dass jede Seite aus <see cref="ViewModels.Settings.SettingsCatalog.Pages"/> hier steht.
/// </summary>
public static class HelpCatalog
{
    /// <summary>Startseite des Fensters: Kacheln aller Abschnitte.</summary>
    public const string Overview = "overview";

    private const string Repo = "https://github.com/CTreitges/whisperloom-desktop/blob/main/";

    public static readonly HelpLink LinuxShortcuts = new("HelpLink_LinuxShortcuts", Repo + "docs/linux-shortcuts.md");
    public static readonly HelpLink LocalModels = new("HelpLink_LocalModels", Repo + "docs/local-models.md");
    public static readonly HelpLink ServerReadme = new("HelpLink_ServerReadme", Repo + "server/README.md");
    public static readonly HelpLink Provisioning = new("HelpLink_Provisioning", Repo + "docs/provisioning.md");
    public static readonly HelpLink Proxy = new("HelpLink_Proxy", Repo + "docs/proxy.md");

    public static readonly IReadOnlyList<HelpTopic> Topics =
    [
        new("start", "basics", "Loom.Icon.Info", "Teal"),
        new("dictation", "basics", "Loom.Icon.Dictation", "Teal", LinuxShortcuts),
        // WD-HELP (F3, R-11): Thema „Stufen“ heißt „Modi“ (Plätze, „Eigene“, „Nach Anweisung“, Prompt einschalten).
        new("modes", "basics", "Loom.Icon.TextStage", "Violet"),
        new("hotkeys", "basics", "Loom.Icon.Hotkeys", "Gray", LinuxShortcuts),
        new("selection", "features", "Loom.Icon.Selection", "Violet", LinuxShortcuts),
        new("history", "features", "Loom.Icon.History", "Blue"),
        new("output", "features", "Loom.Icon.Output", "Blue"),
        new("recognition", "sources", "Loom.Icon.Dictation", "Teal"),
        new("providers", "sources", "Loom.Icon.Recognition", "Green", LocalModels),
        new("company", "sources", "Loom.Icon.Company", "Blue"),
        new("network", "sources", "Loom.Icon.Connections", "Gray", Proxy),
        new("privacy", "more", "Loom.Icon.Privacy", "Green"),
        new("trouble", "more", "Loom.Icon.Warning", "Amber"),
        new("it", "more", "Loom.Icon.System", "Gray", ServerReadme, Provisioning, Proxy),
    ];

    /// <summary>
    /// Übersicht „Was willst du tun?“ (UX-3, hilfe.html Befund 1): Aufgaben als ganze Sätze (<c>Help_Task_&lt;Key&gt;</c>) mit dem
    /// Abschnitt dahinter; die Themen selbst stehen nur in der Seitenleiste. WD-HELP (R-9): „Einen eigenen Modus anlegen“ und
    /// „Prompt einschalten“ führen beide zu „Modi“.
    /// </summary>
    public static readonly IReadOnlyList<HelpTask> Tasks =
    [
        new("start", "start"), new("hotkeys", "hotkeys"), new("customMode", "modes"), new("prompt", "modes"),
        new("selection", "selection"), new("history", "history"), new("recognition", "recognition"), new("company", "company"),
        new("trouble", "trouble"),
    ];

    /// <summary>Einstellungsseite (Id aus dem SettingsCatalog) → Abschnitt.</summary>
    public static readonly IReadOnlyDictionary<string, string> PageTopics = new Dictionary<string, string>
    {
        // UX-2: sieben Aufgaben-Seiten plus Firma. „Verbindungen“ führt zu den Anbietern (der Proxy-Abschnitt verweist von dort).
        ["dictation"] = "hotkeys",
        ["recognition"] = "recognition",
        // WD-HELP: Seite „Modi“ (WD-MODES-UI) hat ihren eigenen Abschnitt; „Text“ erklärt dort „Wer verbessert den Text?“.
        ["modes"] = "modes",
        ["text"] = "modes",
        ["output"] = "output",
        ["connections"] = "providers",
        ["privacy"] = "privacy",
        ["system"] = "start",
        ["company"] = "company",
    };

    /// <summary>
    /// „Einstellung öffnen“ je Abschnitt (WD-HELP, R-10): Seite und Zeile (<c>SettingRow.Path</c>), zu der der Knopf springt und
    /// die er kurz markiert wie ein Suchtreffer. Die Seite ist eine, die laut <see cref="PageTopics"/> zu diesem Abschnitt führt
    /// (Ausnahmen ohne eigene Seite: Diktieren, Markierung, Verlauf, Netzwerk); null-Zeile = nur die Seite. Abschnitte ohne
    /// Eintrag (Fehlerbehebung, IT) beschreiben keine einzelne Einstellung.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, HelpSetting> TopicSettings = new Dictionary<string, HelpSetting>
    {
        ["start"] = new("system", null),
        ["dictation"] = new("dictation", "desktop.hotkeyHold"),
        ["modes"] = new("modes", "refine.promptEnabled"),
        ["hotkeys"] = new("dictation", "desktop.hotkeyHold"),
        ["selection"] = new("dictation", "selection.hotkeyCombo"),
        ["history"] = new("privacy", "history.enabled"),
        ["output"] = new("output", "desktop.insertMode"),
        ["recognition"] = new("recognition", "engine"),
        ["providers"] = new("connections", null),
        ["company"] = new("company", null),
        ["network"] = new("connections", "desktop.proxyMode"),
        ["privacy"] = new("privacy", "history.enabled"),
    };

    /// <summary>
    /// Zusätzliche Zeilen am Ende eines Abschnittstexts (eigene Schlüssel statt Änderung am <c>_Body</c>, Sammeldateien nur additiv).
    /// FOLGE-PRIVACY-HINTS P2: Win+V-Verlauf und Cloud-Abgleich unter „Datenschutz“.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string[]> BodyAddenda = new Dictionary<string, string[]>
    {
        ["privacy"] = ["Folge_Help_privacy_Clipboard"],
    };

    public static HelpTopic? Find(string id) => Topics.FirstOrDefault(t => t.Id == id);

    /// <summary>Schlüssel der Zusatz-Zeilen eines Abschnitts (<see cref="BodyAddenda"/>); leer = keine.</summary>
    public static IReadOnlyList<string> AddendaFor(string topic) => BodyAddenda.TryGetValue(topic, out var keys) ? keys : [];

    /// <summary>Ziel von „Einstellung öffnen“ für den Abschnitt; null = Abschnitt ohne Knopf.</summary>
    public static HelpSetting? SettingFor(string? topic) =>
        topic is not null && TopicSettings.TryGetValue(topic, out var setting) ? setting : null;

    /// <summary>Abschnitt zur Einstellungsseite; unbekannte Seite → Übersicht.</summary>
    public static string TopicForPage(string? page) =>
        page is not null && PageTopics.TryGetValue(page, out var topic) ? topic : Overview;

    /// <summary>Abschnitt zum Schritt des Einrichtungs-Assistenten.</summary>
    public static string TopicForSetup(SetupStep step) => step switch
    {
        SetupStep.Company => "company",
        SetupStep.Recognition => "recognition",
        SetupStep.Stage => "modes",
        SetupStep.Hotkey => "hotkeys",
        _ => "start",
    };
}
