# Verträge (Phase 0)

Stand 2026-10-30. Quelle: `src/WhisperLoom.Core/Contracts/` (Namespace `WhisperLoom.Core.Contracts`).
Die Verträge trennen Core-Text, Core-API und App-Shell, damit diese Teile parallel entstehen können.
**Änderungen nur additiv** (neue Member mit Standardwert, neue Typen). Wer mehr braucht, fragt an
(`VERTRAG? <Änderung + Grund>`), statt still zu ändern.

## Gemeinsame Regeln

- **Threading:** Alles mit I/O ist `async` und nimmt ein `CancellationToken`. `OperationCanceledException`
  (bzw. `TaskCanceledException`) heißt **nur** „Token abgebrochen“ (`ct.IsCancellationRequested`) und wird nie in einen
  anderen Fehler umgedeutet. Ein HttpClient-Zeitlimit wirft ebenfalls `TaskCanceledException`, ohne dass der Token
  abgebrochen ist — Implementierungen wandeln das in `ApiNetworkException` um, damit der Fallback greift.
  Implementierungen blockieren den UI-Thread nicht und sind ohne Synchronisationskontext aufrufbar
  (`ConfigureAwait(false)`). Reine Funktionen (`IRefinePromptBuilder`, `ITextPolisher`) sind synchron und
  threadsicher.
- **Fehler:** Ausnahmetypen aus `Errors.cs` (Namen wie `api/ApiErrors.kt`):

  | Typ | Bedeutung |
  |---|---|
  | `ApiNotConfiguredException` | Zugang unvollständig oder Anbieter kann die Aufgabe nicht — ohne Anfrage |
  | `ApiHttpException` (`StatusCode`) | Server antwortete mit Fehlerstatus |
  | `ApiNetworkException` | DNS, Verbindung, TLS, Zeitlimit |
  | `RefineRejectedException` | Modell hat geantwortet statt bearbeitet, abgeschnitten oder leer |
  | `RefineTruncatedException` (Unterklasse von `RefineRejectedException`, TS-WSTUFEN) | Modell hat an seiner Längengrenze aufgehört (`done_reason`/`finish_reason` „length“) |
  | `LocalNotAvailableException` | Begleitprozess, lokales Modell oder Ollama fehlt |

  Falsche Argumente: `ArgumentException`-Familie.
- **Datenschutz:** Meldungen und `ToString()` aller DTOs enthalten nie Diktattext, Keys oder Header
  (Längen statt Inhalt). Audio liegt nur im Speicher (`AudioBuffer`).
- **Sprache:** `"auto"`, ISO-Code oder `"de+en"` (Deutsch + Englisch, W2-PFIX). Die Prompt-Sprache folgt der wirksamen
  Erkennungssprache (`DictationPipeline.EffectiveLanguage`, bei `"de+en"` nie selbst `"de+en"`): `de` → Deutsch, sonst Englisch.

## Interfaces

### `IDictationPipeline`
Zweck: der ganze Weg eines Diktats — Stille trimmen → Erkennung (`FallbackBackend`) → Verbesserung
(Online → Fallback-Zugang → lokal → Rohtext + Regeln) → Regeln (`ITextPolisher`).

| Methode | Verhalten |
|---|---|
| `Task<DictationResult> RunAsync(DictationRequest, CancellationToken)` | Wirft nur, wenn die **Erkennung** scheitert (`ApiNotConfigured`, `ApiHttp`, `ApiNetwork`, `LocalNotAvailable`) oder abgebrochen wird. Scheitert die Verbesserung, kommt ein Ergebnis mit Rohtext + Regeln und `RefinedText.Skipped`. |
| `Task<RefinedText> RefineAsync(string raw, string language, Refinement, CancellationToken)` | Neu verarbeiten aus dem Rohtext, ohne Audio. Wirft nur bei Abbruch. |

Fake: `WhisperLoom.Core.Testing.FakeDictationPipeline` (Rohtext einstellbar, Ergebnis `"[<stufe>] <roh>"`,
Fehler über `FakeFailure` — `SttHttp`, `SttNetwork`, `SttNotConfigured`, `SttLocalNotAvailable`, `Refine` —,
Verzögerung über `Delay`).

### `ITranscriptionBackend`
Zweck: Spracherkennung über einen Anbieter oder lokal (Port von `TranscriptionBackend`).

| Member | Verhalten |
|---|---|
| `string Label` | Anzeige ("OpenAI", "Lokal"); bei der Fallback-Kombination der zuletzt genutzte. |
| `string Id` | WLD-INT-15 (additiv): fester Bezeichner fürs Log (Anbieter-ID wie `custom`, `openai`, `local`), ohne Leerraum; Standard = `Label`. |
| `Task<TranscriptResult> TranscribeAsync(AudioBuffer, string language, CancellationToken)` | 16 kHz Mono PCM16. Wirft `ApiNotConfigured`, `ApiHttp`, `ApiNetwork`, lokal (`ILocalStt`) `LocalNotAvailable`. Nach Abbruch kein zweiter Upload beim Fallback. |

Fallback-Regel (Phase 1, wie Android 3.9.1): scheitert der erste, erkennt der Fallback dieselbe Aufnahme und bleibt
für den Auftrag gesetzt; scheitern beide, geht der Fehler des ersten raus.

### `ITextRefiner`
Zweck: Textverbesserung über einen Online-Zugang (OpenAI-kompatibles `/chat/completions` oder native Ollama-API).

| Member | Verhalten |
|---|---|
| `string ModelLabel` | Modell für die Anzeige. |
| `Task<string> RefineAsync(string raw, string language, Refinement, CancellationToken)` | KI-Fassung ohne Regeln. Leer oder `RefineMode.Off` → Rohtext ohne Anfrage. Wirft `ApiNotConfigured`, `RefineRejected`, `ApiHttp` (bei 400 erst nach zweitem Versuch ohne `temperature`), `ApiNetwork`. |

### `IRefinePromptBuilder`
Zweck: System-Prompt je Stufe und Sprache zusammensetzen (Port von `RefinePrompt`; Fragmente als eingebettete
Ressourcen, Parität per `check_prompt_parity.py`). Synchron, rein.

| Methode | Verhalten |
|---|---|
| `string Build(RefineMode, bool german, bool smartFillers, bool paragraphs = true, bool isShort = false)` | `ArgumentException` bei `RefineMode.Off`. |
| `string UserText(string raw, bool german)` | Diktat als abgegrenzter Datenblock. |

### `ITextPolisher`
Zweck: Regeln ohne KI — Füllwörter, Großschreibung, Leerzeichen (Port von `TextPolisher`). Synchron, wirft nie.

| Methode | Verhalten |
|---|---|
| `string Polish(string raw, PolishOptions)` | Leer → leer. |
| `IReadOnlyList<string> BuiltinFillers(string language)` | Eingebaute Liste für die Einstellungen. |

### `ILocalStt : ITranscriptionBackend`
Zweck: lokale Erkennung über den whisper.cpp-Begleitprozess auf 127.0.0.1 (Phase 4).
`Task<bool> IsReadyAsync(CancellationToken)` prüft Modell und Startbarkeit, ohne zu starten; wirft nur bei Abbruch.
`TranscribeAsync` wirft `LocalNotAvailableException`, wenn Modell oder Prozess fehlen.

### `ILocalRefiner : ITextRefiner`
Zweck: lokale Textverbesserung über Ollama auf 127.0.0.1:11434 (Phase 4).
`Task<bool> IsReadyAsync(CancellationToken)` prüft Erreichbarkeit und Modell (`/api/tags`); wirft nur bei Abbruch.
`RefineAsync` wirft `LocalNotAvailableException`, wenn Ollama oder Modell fehlen.

### `ISecretStore`
Zweck: API-Keys außerhalb von `settings.json`. Windows: Credential Manager, Ziel `WhisperLoom:<name>`;
Linux: Secret Service (`secret-tool`); sonst `~/.config/whisperloom/secrets.json` mit Rechten 600 und Hinweis in der UI.
Tests nutzen das Präfix `WhisperLoom-Test-<id>:` und löschen ihre Einträge.

| Member | Verhalten |
|---|---|
| `string Kind` | "Credential Manager", "Secret Service", "Datei" — für die UI. |
| `Task<string?> GetAsync(name, ct)` | null = nichts gespeichert. |
| `Task SetAsync(name, value, ct)` | Ersetzt; `ArgumentException` bei unbekanntem Namen oder leerem Wert. |
| `Task DeleteAsync(name, ct)` | Nichts gespeichert ist kein Fehler. |
| `Task<bool> ExistsAsync(name, ct)` | TS-WLINUX, additiv: vorhanden ja/nein ohne den Wert (`status`). Standard über `GetAsync`; Secret Service per D-Bus `SearchItems`. |

Namen: `SecretNames.Stt`, `SttFallback`, `Llm`, `LlmFallback`. Werte erscheinen nie in Logs, Exporten oder Meldungen.
**Abweichung vom Goal** (dort `WhisperLoom:<anbieter>`): je Zugang statt je Anbieter, wie die Key-Felder in
`Prefs.kt`. Grund: Erkennung, Verbesserung und die beiden Fallbacks können beim selben Anbieter verschiedene Keys
haben (z. B. eigener Server mit anderem Token); „wie Erkennung“ (`llm.providerId = same`) liest den Key `stt`.
Credential-Manager-Ziele heißen damit `WhisperLoom:stt`, `WhisperLoom:llm`, … (passt zu `WhisperLoom:*` in A2.2).

### `IHistoryStore`
Zweck: Verlauf nur als Text (Roh, Ergebnis, Stufe, Anbieter, Zeit), abschaltbar, Standard 50 Einträge.

| Methode | Verhalten |
|---|---|
| `Task AddAsync(HistoryEntry, ct)` | Schreibt nichts, wenn der Verlauf aus ist; kürzt auf die Höchstzahl (älteste zuerst). |
| `Task<IReadOnlyList<HistoryEntry>> ListAsync(ct)` | Neueste zuerst. |
| `Task<HistoryEntry?> GetAsync(id, ct)` | null = unbekannt. |
| `Task<bool> DeleteAsync(id, ct)` | false = gab es nicht. |
| `Task ClearAsync(ct)` | |

Ablagefehler: `IOException`.

## DTOs

| Typ | Inhalt |
|---|---|
| `AudioBuffer` | `ReadOnlyMemory<short> Samples`, `SampleRate` (16 000), `DurationMs`, `IsEmpty`. |
| `DictationRequest` | `Audio`, `Language`, `Refinement`. |
| `DictationResult` | `Raw`, `Language` (wirksam), `DurationMs`, `Result` (`RefinedText`), `SttLabel`, `UsedSttFallback`, `SttId` (WLD-INT-15, additiv: Anbieter-ID = `ITranscriptionBackend.Id` fürs Log, null = unbekannt), `Text`. |
| `RefinedText` | `Refinement`, `Text`, `Model?`, `Skipped?`, `Note?`, `SkippedClass?` (Fehlerklasse zu `Skipped`, fürs Log; TS-WSTUFEN, additiv), `ControlChars` (Zahl der Steuerzeichen aus Erkennung und KI-Antworten, fürs Log; additiv), `Unchanged` (die KI gab den Rohtext unverändert zurück; additiv), `Refined` (= Model gesetzt), `KeyMissing` (ohne KI, weil dem Zugang der Key fehlt; additiv), `Notice` (`RawOnly`, `RawNoKey`, `Unchanged` oder `None`: was der Nutzer erfährt). Port von `Refined`. |
| `TranscriptResult` | `Text`, `DetectedLanguage?`. |
| `ProviderInfo`, `ModelOption` | Katalogdaten eines Anbieters (Port der Daten von `Provider`/`ModelOption`), keine Keys. |
| `ApiStyle` | `OpenAi`, `Ollama`, `ElevenLabs`. |
| `PolishOptions` | Optionen von `ITextPolisher`. |
| `HistoryEntry` | Verlaufseintrag (siehe oben). W2-OUT, additiv: optional `Versions` (letzter Parameter, `null` = nur die damalige Fassung `Text`, so wie ältere Dateien; im JSON fehlt `versions` dann). `Raw` ist der Ursprung und wird nie überschrieben. W2-SEL, additiv: optional `Source` (letzter Parameter; `null` = Diktat, im JSON fehlt `source` dann; `HistoryEntry.SourceSelection` = `"selection"` für „Markierung verarbeiten“, `Raw` ist dann die Markierung). Android kennt dasselbe Feld (`bubble`/`keyboard`). |
| `HistoryVersion` | W2-OUT: eine Fassung (`Processing` = Stufen-Schlüssel oder `edited` für den bearbeiteten Ursprung, `Text`, `CreatedAt`, `Model`, `Failed`, `Edited`); je Eintrag höchstens eine Fassung je Schlüssel, Ersetzen am Platz. Bearbeiten und Neu verarbeiten schreiben den Eintrag per `AddAsync` unter derselben Id. |

## Stufen: `RefineMode` und `Refinement` (portiert)

- `RefineMode`: `Off`, `Polish`, `Beautify`, `Summarize`, `Readable` (nie wählbar), `Prompt`; Schlüssel über
  `RefineModes.Key()`/`FromKey()` (Unbekanntes → `Off`), `ModelStage()`, Listen `Settings`, `ModelStages`,
  `ParagraphStages`, `SettingsFor(promptEnabled)`.
- `RefineWay` (`Dictation`, `Share`), `PolishCleanup` (`Plain`, `Clean`, `Readable`), `SummarizeForm` (`Auto`, `Prose`)
  mit Schlüsseln über `RefineKeys`.
- `Refinement(Mode, SmartFillers, Paragraphs)` mit `Refinement.Of(way, stage, cleanup, paragraphs, form)` — 1:1 wie
  `Refinement.kt`, abgesichert durch `RefinementTest` (7 Fälle wie Kotlin, `docs/test-mapping-contracts.md`).

## Settings-Modell v1

`Contracts/Settings/WhisperLoomSettings.cs`, JSON über `SettingsJson` (camelCase, `schemaVersion: 1`).

- Felder und Standardwerte aus `Prefs.kt` (PREFS_VERSION 7): Sprache, Engine, Erkennung (Anbieter, URL, Modell,
  Zeitlimit, Kontext-Wörter, Datei), Erkennungs-Fallback, Textverbesserung (Anbieter oder `same`, Modell, Modell je
  Stufe), Verbesserungs-Fallback, Stufe des Diktats mit Bereinigung/Form/Absätzen, Share-Abschnitt (ohne Funktion,
  für den Sync), Nachbearbeitung (Füllwörter, Großschreibung, Leerzeichen), Lokal, Verlauf.
- Stufen, Bereinigung und Form stehen als Schlüssel; Unbekanntes gilt wie auf Android als Standard.
  Ausnahme `refine.stage = "paragraphs"` (Altwert der früheren Stufe „Absätze“, kann aus Android kommen): gilt als
  `polish`, wie `Prefs.refineMode`. `RefineModes.FromKey("paragraphs")` ergäbe `Off` — beim Lesen der Stufe beachten.
- **Keine Keys** im Modell — die liegen im `ISecretStore`.
- **Nicht übernommen** (Android-UI, auf Desktop ohne Bedeutung): `vocab_file_name`, `welcome_seen`, `overlay_skipped`,
  `setup_skip_*`, `tutorial_seen`, `float_x`/`float_y`, `agent_enabled`, `agent_tutorial_seen`, Legacy `agent_url`/`agent_token`.
  `stt.vocabularyFile` ist ein Dateipfad (Android: `content://`-URI) und wird **nicht** synchronisiert.
  Umsetzung: `SyncImport.Preview` übernimmt das Feld nicht, `SyncExport` lässt es weg; nur das Provisioning setzt es.
  `VocabularySource` liest nur `.md`, `.markdown` und `.txt`.
- Lesen: unbekannte Felder werden toleriert, fehlende bekommen ihren Standardwert, `null` für einen Abschnitt →
  `JsonException`, neueres Schema → `NotSupportedException`. Migration kommt mit dem ersten Schema-Wechsel.
- Speichern: unbekannte Felder der **obersten Ebene** (z. B. `android`) bleiben über `Extra` (`[JsonExtensionData]`)
  erhalten; unbekannte Felder **innerhalb** bekannter Abschnitte gehen verloren.
- Spätere Phasen ergänzen additiv (z. B. Desktop-Abschnitt mit Hotkeys, Ausgabe, Proxy; Policy für Provisioning).

## Lauf 2 (W2-C0): Richtlinie mit drei Stufen, neue Abschnitte, Server-API

Stand 2026-11-01. Felder und Regeln im Detail: [settings-format.md](settings-format.md) („Richtlinie: drei Stufen“,
neue Felder), Client↔Server: [server-api.md](server-api.md).

| Typ / Member | Inhalt |
|---|---|
| `ManagedState` (`Free`, `Default`, `Fixed`), `ManagedStates.Key()`/`FromKey()` | Stufe je Pfad; JSON `"free"`/`"default"`/`"fixed"` (`FromKey`: unbekannt → null) |
| `PolicySettings.Defaults` | Vorgaben: Blatt-Pfad → Firmenwert (`JsonElement`); in `policy.json` als `defaults` |
| `PolicySettings.StateOf(path)` | Fest vor Vorgabe vor Frei, für Blätter und Abschnitte |
| `PolicySettings.IsLocked(path)` | jetzt ohne Groß-/Kleinschreibung; nie für Tastenkürzel und `management.*` außer `management.allowLeave` |
| `PolicySettings.FromProvisioning(policy, settings, warnings)` | neue Überladung: `lockSettings` + `levels`; die alte Überladung (nur `lockSettings`) bleibt |
| `ManagedDefaults.TrackOverrides / IsOverridden / Reset` | User-Override je Pfad (`management.overrides`) und „Auf Firmenvorgabe zurücksetzen“ |
| `ManagedPaths.IsAtOrBelow / IsHotkey / IsManagement / CanBeFixed / Find / Set` | Pfad-Regeln, alle ohne Groß-/Kleinschreibung |
| `WhisperLoomSettings.Output` (`OutputSettings`: `AlwaysCopy`, `PressEnter`) | Ausgabe |
| `WhisperLoomSettings.Selection` (`SelectionSettings`: `HotkeyCombo`, `FloatingButton`, `CtrlRightClick`) | Markierung verarbeiten |
| `WhisperLoomSettings.Providers` (`ProvidersSettings.Custom` → `CustomProvider`) | eigene Anbieter, Verweis `custom:<id>` |
| `OfflineSettings.CustomModels` (`CustomWhisperModel`), `OfflineSettings.CustomModelPrefix` | eigene Whisper-Dateien, `offline.model = "custom:<name>"` |
| `WhisperLoomSettings.Management` (`ManagementSettings`) | Firmen-Anbindung + `Overrides`; nie exportiert, nie importiert |
| `LocalServer` | Eintrag von `local.servers` (App-Abschnitt `local`, `LocalSettings.Servers`, dazu `TextEngine`, `BundledModel`) |
| `SecretNames.Device` (`"device"`) | Geräte-Token des Firmen-Servers; nicht in `SecretNames.All`, nie per Provisioning |
| App: `AppProfile.PressEnter` | `bool?`: null = Erben (`output.pressEnter`), true/false = An/Aus. Einzige Typänderung: `bool` → `bool?` liest alte Dateien unverändert; Aufrufer nutzen bis W2-OUT `?? false` |

### W2-LOCAL: Anbieter-Verzeichnis, Einträge mit eigenem Key (additiv)

| Typ / Member | Inhalt |
|---|---|
| `ProviderInfo.Family` (optional, `""`) | nur bei Einträgen außerhalb des Katalogs: Katalog-ID, deren Regeln gelten (`custom`, `anthropic`, `ollama`, `elevenlabs`). Gesetzt = feste Adresse; Fähigkeit über die Modell-Listen (`null` = kann es nicht, leer = Modelle vom Server) |
| `Core/Api/ProviderDirectory` + `IProviderSource` (`Prefix`, `Providers`) | löst `*.providerId` auf: Katalog, `custom:<id>` (`CustomProviderSource`), `local:<name>` (`LocalServerSource`); weitere Quelle per `With(source)` (W2-ENR: `company:`). Unbekannte ID mit Präfix → Anbieter ohne Adresse (nie OpenAI) |
| `ProviderDirectory.KeyOf(entry)`, `WithKeys(...)` | Key eines Eintrags: nur sein eigener, nie der des Zugangs, nie geerbt; lokale Server nie |
| `AccessResolver.Resolve*(…, providers)` | optionaler Parameter; Einträge nutzen nie Adresse oder Key des Zugangs |
| `SecretNames.ForProvider(id)`, `IsProviderKey(name)` | Key-Name eines eigenen Anbieters = Anbieter-ID `custom:<id>`; die Key-Ablagen akzeptieren ihn |
| `AccessKeys.Providers` | Keys der eigenen Anbieter (Name → Key); `SettingsAccess.KeysAsync(store, ct, settings)` lädt sie |
| `*.providerId = "local:<name>"` | Eintrag aus `local.servers` dieses Geräts (gerätebezogen; ein Import ohne passenden Server ist ein Fehler) |
| App-Abschnitt `local.textServer` | Name des Text-Servers bei `textEngine = "server"`, `""` = erster; gerätebezogen wie `local.servers` |
| `Core/Local/WhisperModels` | `offline.model` → Datei; `custom:<name>` fällt nie still auf Small zurück (Meldung bei fehlendem Eintrag, fehlender Datei, keiner ggml/gguf-Magic) |
| `Core/Local/TextModelCatalog`, `LocalServerRefiner` | mitgelieferte Textmodelle (Apache-2.0, SHA-256), lokaler OpenAI-kompatibler Text-Server |

Abweichungen von den Namensvorschlägen des Issues: `selection.hotkey` heißt `selection.hotkeyCombo` (kein Schema-Feld
darf auf `key` enden, Test `KeinKeyFeldImSchema`); `local.servers[].kind` (`stt`/`text`) nennt den Zweck.

### W2-SEL: Markierung verarbeiten (additiv)

| Typ / Member | Inhalt |
|---|---|
| `HistoryEntry.Source` | siehe oben; `"selection"` = Eintrag aus „Markierung verarbeiten“ |
| `Core/Output/OutputDecision.IsCautious(process, windowClass)` | „Vorsichtig“ einfügen: Browser (`IsBrowser`) oder Electron-Fenster (Klasse `Chrome_WidgetWin_1`, `ChromiumWindowClass`) – bei Fokus „unbekannt“ alte Zwischenablage zurück (Entscheidung Christof 2026-11-01) |
| App: `IWindowAdapter.WindowClass(hwnd)` | Klasse des Zielfensters; Default-Methode `""`, bestehende Implementierungen bleiben gültig |
| CLI/IPC `process-selection [--stage <stufe>]` | Windows: Markierung des Vordergrundfensters → Wähler bzw. sofort mit Stufe; Linux: Primärauswahl → Wähler-Fenster bzw. Stufe → Zwischenablage. Antwort `picker`, `done`, `instruction`, `empty`, `password`, `no-tool`, `stage-locked`, `stage-unavailable`, `busy`, `unavailable` |
| `status --json` | `input.selection` (`picker`, `pickerOpen`, `options`, `highlighted`, `button` [x, y], `buttonVisible`, `pickerRect`), `input.mouseHook`, `history.latest.source` |
| App-Abschnitt `desktop.profiles[].floatingButton` | `null` = wie `selection.floatingButton`, `false` = hier nie |
| `desktop.hotkeyRewrite` | entfällt; Migration nach `selection.hotkeyCombo` beim Laden (`SelectionMigration`) |

### W2-PFIX: Android CTR-273 und TD-A4 (additiv)

| Typ / Member | Inhalt |
|---|---|
| `WhisperLoomSettings.LanguageDeEn` (`"de+en"`) | Sprache „Deutsch + Englisch“: gpt-transcribe bekommt `languages[]=de` und `=en`, alle anderen Erkenner kein Sprachfeld (whisper.cpp `auto`); wirksam ist die erkannte Sprache, sonst `de` |
| `ModelOption.KeywordsField` | optional (letzter Parameter, `null`): Multipart-Feld für das Vokabular als Einzelbegriffe zusätzlich zu `prompt` (gpt-transcribe `keywords[]`) |
| `ProviderInfo.SttBiasField` | optional (letzter Parameter, `null`): Wortlisten-Feld statt `prompt` (Mistral `context_bias[]`, ≤ 100, mehrteilige Begriffe mit `_`) |
| `TranscriptResult.DetectedLanguage` (unverändert) | kommt jetzt auch aus `languages[0].code` (gpt-transcribe), ISO 639-3 → 639-1 |
| `SyncDocument.RetiredModels`, `ImportPreview.RetiredModels`, `ProvisioningPlan.RetiredFixed` | TD-A4: Pfade, deren abgeschaltetes OpenAI-Modell beim Lesen (nur Abschnitte mit eigenem `providerId`) bzw. auf dem zusammengeführten Stand auf den Nachfolger ging (`ProviderCatalog.SuccessorOf`, `RetiredModels.Apply`/`ApplyFull`), bzw. die davon festen (Fest) — nur Pfade, kein Wert. `RetiredModels.ApplyDefaults` stellt Vorgabe-Werte der Richtlinie um. |

### WD-MODES-CORE: Eigene Modi, Plätze, Modus „Nach Anweisung“ (additiv)

Vertrag für Format, Plätze und Vorlage: `contract-slots.md` des Runs (gleich auf Android); Format in `docs/settings-format.md`.

| Typ / Member | Inhalt |
|---|---|
| `RefineMode.Instruct` (Schlüssel `instruct`) | „Nach Anweisung“: das Diktat ist die Anweisung, das Modell schreibt den Text. `ModelStage()` = `Prompt` (kein Schlüssel `llm.stageModels.instruct`); nicht in `RefineModes.Settings`/`SettingsFor`/`ModelStages` — die Plätze kommen aus `CustomModeRules.Slots`. Gesperrt (`refine.promptEnabled` aus) gilt er wie `Prompt` als `Polish` (`SettingsAccess.DictationStage`) |
| `RefineModes.IsGenerative(mode)` | `Prompt` und `Instruct`: keine Füllwort-/Groß-Regeln danach, Gliederung bleibt (`PolishPlan`) |
| `Refinement.Custom` (`CustomMode?`, init) / `Refinement.ForCustom(mode)` | eigener Modus, läuft als `Instruct` mit der Anweisung des Modus; `ToString()` nennt nur `CustomMode(<id>)`, nie die Anweisung |
| `CustomMode` (`Id`, `Name`, `Instruction`, `Model`, `Extra`) | Eintrag von `refine.customModes`; unbekannte Felder in `Extra` |
| `RefineSettings.CustomModes` / `CustomActive` / `Slots` / `Extra` | neue Felder; `Slots` roh (`null` = Standard), unbekannte `refine`-Felder in `Extra` |
| `CustomModeRules` | `DefaultSlots`, `BuiltinSlotKeys`, `CustomPrefix` (`custom:`), `SlotCount` (4), `IsValidId`, `Unlocked(refine)` (= `PromptEnabled`), `Find`, `Active(refine)` (freigeschaltet und vorhanden, sonst `null`), `Slots(refine)` (Leseregeln), `CustomIdOf(slot)`, `Next(refine)` (Durchschalten mit Umlauf, `""` ohne Modi), `Validate(refine, errors)` (Import), `MsgNoInstruction`/`EmptyInstructionClass` |
| `SettingsAccess.DictationRefinement(refine)` | aktiver eigener Modus vor der Stufe |
| `SettingsAccess.LlmModelFor(s, Refinement)`, `ModelMode(Refinement)`, `Llm(s, keys, lookup, Refinement)`, `LlmFallback(s, keys, lookup, Refinement)` | Modell je Modus: `model` des Modus, leer = Stufe `polish`; Empfehlung wie Glätten |
| `InstructPrompt.Messages(raw, german, refinement)` | `instruct`: System = `Prompts/<lang>/instruct.txt`, Nutzer = `<anweisung>`-Block (beide Sprachen); eigener Modus: System = `Prompts/<lang>/custom.txt` (wortgleich Android `RefinePrompt.custom`) mit der Anweisung im Block `<auftrag>`/`<task>`, Nutzer = Diktat in `<diktat>`/`<dictation>`; Block-Tags im Text entschärft (`Neutralize`) |
| `TextCleanup.CleanGenerated(output)` | Nacharbeit für `Instruct`: Vorrede und Verpackung weg, ohne Längenprüfung |
| `TextCleanup.Finish(raw, mode, output, boundary = null)` | Vertrag V10: Markierungen mit dem Begrenzer der Anfrage fallen auf jedem Weg weg; steht er danach noch im Text, `RefineRejectedException(MsgEmpty)` wie bei einer leeren Antwort. `TextRefiner` gibt den Begrenzer immer mit |
| `ImportPreview.CustomModeChanges` (`CustomModeChange(Id, Name, FirstLine, IsNew)`) | Nachtrag V2: neue und geänderte eigene Modi einer Import-Datei; `SyncImport.Preview` setzt `refine.customActive`/`desktop.profiles[].customActive` nie auf sie (Warnung, bisherige Wahl bleibt); Provisioning ausgenommen. `Name` und `FirstLine` sind Anzeigetext (ohne Steuerzeichen, gekürzt; ohne sichtbaren Namen die ID), `Id` steht wörtlich da |
| `RefinedText.Skipped` = `CustomModeRules.MsgNoInstruction`, `SkippedClass` = `EmptyInstruction` | eigener Modus mit leerer Anweisung: kein Aufruf, Rohtext mit Regeln |
| `SyncValidator` | zusätzlich `refine.customModes[i].id` (Muster, doppelt) und `refine.customActive`; `refine.slots` nie ein Fehler |

### WD-TOUR: Einstiegs-Tour „gesehen“ (additiv)

Kein neuer Typ im Core: Der Stand steht im App-Abschnitt `desktop`, den der Core nur durchreicht (`Sections`).

| Typ / Member | Inhalt |
|---|---|
| App-Abschnitt `desktop.tourSeenVersion` (`DesktopSettings.TourSeenVersion`, Zahl) | zuletzt gesehene Tour-Version (`TourCatalog.Version`, derzeit 1); fehlt das Feld oder ist es 0, gilt die Tour als nie gesehen. Gerätelokal (`DeviceLocal`): Export, Sync und Provisioning lassen es weg, ein Import überschreibt es nicht. Format in `docs/settings-format.md` |


### WL-IPC: Befehle an die laufende Instanz (additiv)

Kein Feld ändert sich: Jede Antwort trägt weiter den vollen Status (`status --json`) mit `lastRaw`, `lastResult` und `history.latest`.

| Typ / Member | Inhalt |
|---|---|
| App: `IpcProtocol.MaxRequestBytes` (64 KiB), `MaxResponseBytes` (16 MiB) | Obergrenzen je Richtung, ersetzen `MaxLineChars`; was länger ist, gilt als nicht lesbar |
| App: `Program.Forward` | wiederholt nur das Verbinden; steht die Verbindung, geht der Befehl genau einmal hinaus |

**Exit-Codes der Befehlszeile.** Exit 0 heißt bei Verben an die laufende App: angenommen und beantwortet, nicht immer gelungen. Skripte prüfen deshalb auch die Meldung, und zwar ohne `--json`: Damit entfällt sie.

| Exit | Bedeutung |
|---|---|
| 0 | Verb an die App: Antwort auf stdout, Meldungen je Verb siehe unten · lokales Verb: gelungen |
| 1 | Verb an die App: Meldung aus der Spalte „Exit 1“ unten oder `unknown-verb`, wenn die laufende App älter ist und das Verb nicht kennt (stdout) · Verbindung stand, aber keine lesbare Antwort, auch nach 10 Minuten Warten: Befehl möglicherweise ausgeführt oder noch in Arbeit (Meldung auf stderr, stdout leer, auch bei `--json`) · Verben, die die App selbst starten: eine Instanz läuft, nimmt aber keine Verbindung an (`WhisperLoom antwortet nicht.` auf stderr) · lokales Verb: gescheitert, Grund auf stderr (Ausnahme `join`, siehe unten) · Linux, vor jedem Verb, auch bei `--version` und `status --json`: kein privater Socket-Ordner (Meldung auf stderr, stdout leer) |
| 2 | Aufruf falsch: Meldung und Aufrufübersicht auf stderr; `bench` mit unbekanntem Modell: nur die Meldung |
| 3 | App läuft nicht oder ist nicht erreichbar, z. B. mit anderer Rechtestufe gestartet: `WhisperLoom läuft nicht.` auf stdout, mit `--json` `{"running":false}`. Nur Verben, die eine laufende App brauchen: `stop`, `cancel`, `pause`, `resume`, `stage`, `status`, `quit`, `reprocess`, `reinsert`, `recent-insert`, `history-copy`, `focus-probe`, `retry`, `sync` |
| 4 | nur `update`: von der IT abgeschaltet (`updatesEnabled: false`), Meldung auf stderr |
| andere | unerwarteter Abbruch durch eine nicht abgefangene Ausnahme, z. B. beim Start der App ohne Zugriffsrechte auf den Datenordner. `join`, `export`, `import` und `provision` melden fehlende Zugriffsrechte auf stderr und enden mit 1, ebenso `key` (`policy.json`, Key-Ablage) und `update` (`policy.json`). Ist nur `settings.json` gesperrt, prüft `update` im Kanal „Stabil“, und `key` läuft weiter |

`toggle`, `start`, `process-selection`, `show`, `setup`, `settings`, `help` und der Aufruf ohne Verb starten die App selbst, wenn keine läuft. Der Aufruf ist dann die App: keine Antwort auf stdout, auch nicht bei einem Fehler wie `audio-unavailable`; er endet erst mit der App, bei normalem Beenden mit Exit 0. Unter Windows löst er sich dabei von der Konsole des Aufrufers: Strg+C oder das Schließen des Fensters beendet die App nicht. Einen Befehl, den der Aufruf selbst erledigt (z. B. `update`, `import`, `provision`), brechen beide dagegen ab, auch wenn die Eingabeaufforderung schon wieder da ist. `key set` liest den Wert dort nur aus einer Pipe oder Datei, nie aus dem Konsolenfenster.

**Meldungen der laufenden App** (stdout; mit `--json` steht dort statt der Meldung immer der Status):

| Verb | Exit 0 | Exit 1 |
|---|---|---|
| `toggle` | `recording`, `done`, `busy`, `skipped`, `too-short`; Linux auch `cancelled` | `audio-unavailable`, `error` |
| `start` | `recording`, `already-recording`, `busy`, `skipped` | `audio-unavailable` |
| `stop` | `done`, `not-recording`, `busy`, `tap`, `too-short` | `error` |
| `cancel` | `cancelled`, `idle` | – |
| `pause` | `paused`, `not-recording` | – |
| `resume` | `recording`, `not-paused`, `capped` | – |
| `stage` | `stage=<modus>` | `stage-locked`, `stage-unavailable` |
| `reprocess` (Stufe, `instruct`, `custom:<id>` oder `custom` = „Eigene“; ohne Angabe der Modus, der gerade gilt) | `done`, `skipped`, `busy`, `cancelled`, `stage-locked` (anders als bei `stage`) | `no-entry`, `error`, `stage-unavailable` |
| `retry` | `done`, `busy` | `nothing`, `error` |
| `reinsert`, `recent-insert` | `copied`; Windows mit laufendem Tastatur-Hook stattdessen `busy` oder das Ergebnis des Einfügens (`InsertOutcome`, z. B. `Pasted`, `ClipboardOnly`), auch wenn nichts im Ziel ankam (`TargetGone`, `PasswordField`). Der Hook läuft auch bei ausgeschalteten Tastenkürzeln (`desktop.hotkeysEnabled`); wurde die App mit `--test-audio` gestartet, nur bei `--hotkeys`, mit `--output-file` nie | `no-entry`, `error` |
| `history-copy` | `copied` | `no-entry`, `error` |
| `process-selection` | `done`, `instruction`, `busy`; nur Windows: `picker` (Wähler ist offen, das Ergebnis der Wahl wird nicht gemeldet; Linux wartet darauf) | jede andere, z. B. `stage-locked`, `stage-unavailable`, `mode-locked`, `empty`, `password`, `cancelled`, `no-tool`, `unavailable`, `audio-unavailable`, `error` |
| `sync` | jedes Ergebnis, auch ein gescheitertes: `sync=synced`, `sync=notmodified`, `sync=pending`, `sync=offline`, `sync=failed`, `sync=blocked`, `sync=revoked`, `sync=notmanaged` (Gerät ohne Firma) | Einstellungen oder Key-Ablage nicht schreibbar (`Der Befehl ist unerwartet gescheitert (…).`); `not-managed` nur in einem Host ohne `Manager` (Tests), nie in der fertigen App |
| `status` | `state=… stage=… language=…` | – |
| `show`, `setup`, `settings`, `help`, ohne Verb | `shown` | – |
| `focus-probe` | `<Klasse> <Control-Type>`, auch `Unknown 0` | – |
| `quit` | `quitting` | – |

**Lokale Verben** (laufen im aufrufenden Prozess, brauchen keine App):

| Verb | Exit-Codes |
|---|---|
| `--version`, `--help`, `-h` | 0 |
| `key set`, `key delete` | 0 · 1: Key von der IT gesperrt, Name unbekannt, Wert leer, `policy.json` beschädigt bzw. nicht lesbar oder Ablage nicht erreichbar; unter Firmen-Verwaltung bei `key set` auch, wenn der Key gespeichert ist, sein Ziel aber nicht (dann steht `ok set …` auf stdout) |
| `export`, `import`, `provision` | 0, auch wenn gesperrte Werte ausgelassen wurden (`import`: `locked …` auf stdout; `provision` auf einem Gerät unter Firmen-Verwaltung: `warn …` auf stderr; ebenso bei einer Server-Adresse mit `http://` zu einem anderen Rechner im eigenen Netz) · 1: Datei oder eigene Einstellungen ungültig bzw. nicht lesbar, Ziel nicht schreibbar; bei `import` und bei `provision` unter Firmen-Verwaltung auch `policy.json` ungültig bzw. nicht lesbar; bei `import` und `provision` auch Key-Ablage nicht erreichbar oder ein Verstoß gegen die Richtlinie (`provision`: die der Datei, unter Firmen-Verwaltung auch die der Firma). `import` gibt seine Vorschau (`change …`, `locked …`) auch bei Exit 1 auf stdout aus, sofern sich Datei, eigene Einstellungen und `policy.json` auswerten ließen und die Key-Ablage erreichbar war |
| `join` | 0: wartet auf Freigabe oder freigegeben, auch wenn der erste Abgleich scheitert (`sync=offline`, `sync=failed` in der Ausgabe); bei `http://` zu einem anderen Rechner im eigenen Netz steht `warn …` auf stderr · 1: Fehler (stderr) oder Gerät gesperrt bzw. widerrufen; dann steht `ok join state=blocked …` bzw. `state=revoked` auf stdout |
| `update` | 0: aktuell oder Installation gestartet · 1: nicht installiert, `policy.json` beschädigt bzw. nicht lesbar oder Fehler · 4: siehe oben |
| `bench` | 0 · 1: Fehler · 2: Modell unbekannt |

Nach Erfolg schicken `import` (nicht mit `--dry-run`), `provision` und `join` ein `reload` an die laufende App. Der Exit-Code bleibt der des Befehls:

| Lage | Ausgabe |
|---|---|
| App antwortet | `reloaded` oder `error` als weitere Zeile auf stdout, bei einem unerwarteten Fehler `Der Befehl ist unerwartet gescheitert (…).`. Bei `error` (z. B. `policy.json` oder `policy-fixed.json` gerade nicht lesbar) behält sie ihren alten Stand und kann die Änderung beim nächsten Speichern oder Abgleich überschreiben: Befehl gleich wiederholen. Keys aus der Datei sind dann schon gespeichert und gehen bis dahin an die alte Adresse. Fehlt `policy-fixed.json` oder ist sie beschädigt, holt ein Gerät unter Firmen-Verwaltung die festen Werte gleich neu; ohne Firmen-Server schreibt erst `provision` die Datei neu, bis dahin endet jedes `reload` mit `error`. Beschädigt ist sie auch, wenn ein Pfad doppelt dasteht oder ein Wert den falschen Typ hat (z. B. eine Zahl bei `stt.vocabulary`). Fehlt darin nur der Wert eines festen Pfads oder ist einer unter `desktop` unlesbar, gelten die übrigen und das `reload` gelingt; ein Gerät unter Firmen-Verwaltung holt auch dann alle Werte gleich neu. Scheiterte nur das Leeren des Verlaufs, gilt der neue Stand schon, und der Abgleich mit der Firma läuft trotzdem gleich |
| Verbindung stand, keine lesbare Antwort | Meldung auf stderr |
| App läuft unter Windows mit anderen Rechten als der Befehl, z. B. eins von beiden als Administrator | `warn …` auf stderr. Sie behält ihren alten Stand und kann die Änderung beim nächsten Speichern überschreiben: App beenden, `import` oder `provision` wiederholen, App starten. Nach `join` App beenden und starten, den Befehl nur wiederholen, wenn das Gerät danach nicht verbunden ist |
| App läuft nicht oder ist aus einem anderen Grund nicht erreichbar (unter Linux auch bei anderen Rechten) | keine |
