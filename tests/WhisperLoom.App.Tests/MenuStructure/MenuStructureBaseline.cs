namespace WhisperLoom.App.Tests.MenuStructure;

/// <summary>
/// Alte Struktur vor WD-MENU (Stand <c>origin/feat/wd-modes-ui</c> d14005e): Pfad → Seite, abgeschrieben aus der Zähltabelle
/// von WD-REVIEW (74 Einträge) plus die drei Vertragsfelder, die WD-MODES-UI auf „Modi“ gebunden hat. Nur die alte Seite ist
/// hier fest; die neue Seite liest der Zähltest aus dem echten Fenster.
/// </summary>
internal static class MenuStructureBaseline
{
    public static readonly IReadOnlyDictionary<string, string> OldPage = Build();

    /// <summary>Die zwölf Einstellungen, die laut Zielstruktur umziehen (Nr. 10, 11, 31–36, 41–44), mit neuer Seite.</summary>
    public static readonly IReadOnlyDictionary<string, string> Moved = new Dictionary<string, string>
    {
        ["desktop.stageFontSize"] = "system", ["desktop.stageDark"] = "system",
        ["refine.stage"] = "modes", ["refine.promptEnabled"] = "modes", ["refine.polishCleanup"] = "modes",
        ["refine.paragraphsPolish"] = "modes", ["refine.paragraphsBeautify"] = "modes", ["refine.summarizeForm"] = "modes",
        ["llm.stageModels.polish"] = "modes", ["llm.stageModels.beautify"] = "modes", ["llm.stageModels.summarize"] = "modes",
        ["llm.stageModels.prompt"] = "modes",
    };

    private static Dictionary<string, string> Build()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        void Add(string page, params string[] paths)
        {
            foreach (var p in paths)
            {
                map.Add(p, page);
            }
        }
        Add("dictation", "desktop.hotkeysEnabled", "desktop.hotkeyHold", "desktop.hotkeyToggle", "desktop.hotkeyStage", "desktop.hotkeyReinsert",
            "desktop.microphone", "selection.hotkeyCombo", "selection.floatingButton", "selection.ctrlRightClick", "desktop.stageFontSize", "desktop.stageDark");
        Add("recognition", "engine", "language", "stt.providerId", "secrets.stt", "stt.model", "stt.baseUrl", "stt.readTimeoutSec", "offline.model",
            "offline.customModels", "offline.accurate", "local.backend", "local.idleMinutes", "stt.vocabulary", "stt.vocabularyFile",
            "sttFallback.enabled", "sttFallback.providerId", "secrets.sttFallback", "sttFallback.model", "sttFallback.baseUrl");
        Add("modes", "refine.slots", "refine.customModes", "refine.customActive");
        Add("text", "refine.stage", "refine.promptEnabled", "refine.polishCleanup", "refine.paragraphsPolish", "refine.paragraphsBeautify",
            "refine.summarizeForm", "llm.providerId", "secrets.llm", "llm.model", "llm.baseUrl", "llm.stageModels.polish", "llm.stageModels.beautify",
            "llm.stageModels.summarize", "llm.stageModels.prompt", "offline.refine", "local.textEngine", "local.bundledModel", "local.textServer",
            "local.ollamaModel", "local.ollamaUrl", "local.ollamaMaxContext", "llmFallback.enabled", "llmFallback.providerId", "secrets.llmFallback",
            "llmFallback.model", "llmFallback.baseUrl", "polish.removeFillers", "polish.autoCapitalize", "polish.trailingSpace",
            "polish.customFillers", "polish.disabledFillers");
        Add("output", "desktop.insertMode", "output.alwaysCopy", "output.pressEnter", "desktop.profiles");
        Add("connections", "providers.custom", "local.servers", "desktop.proxyMode", "desktop.proxyUrl");
        Add("privacy", "history.enabled", "history.size");
        Add("system", "desktop.uiLanguage", "desktop.updateChannel", "desktop.updatePrereleaseAuto");
        return map;
    }
}
