# Einstellungsformat v1

Ein Format für drei Zwecke: `settings.json` im Datenordner, Export/Import zwischen WhisperLoom Desktop und der
Android-App, Provisioning-Dateien der IT. Beispiele: [`tests/fixtures/settings-v1.json`](../tests/fixtures/settings-v1.json)
(vollständig) und [`tests/fixtures/settings-v1-provisioning.json`](../tests/fixtures/settings-v1-provisioning.json)
(Provisioning mit Fake-Keys). Beide Dateien nutzen auch die Tests der Android-App (WLD-P5c).

Umsetzung Desktop: `src/WhisperLoom.Core/Settings/` (Lesen, Migration, Validierung, Import, Export, Provisioning,
Richtlinie), Modell `src/WhisperLoom.Core/Contracts/Settings/WhisperLoomSettings.cs`.

## Grundregeln

- JSON-Objekt, UTF-8, Feldnamen in camelCase. Kommentare und ein Komma am Ende sind beim Lesen erlaubt.
- `schemaVersion` (Zahl) gibt das Schema an. Fehlt das Feld, gilt die Datei als Schema 0 und wird migriert.
  Eine Datei mit höherer Version als bekannt wird abgelehnt („Bitte WhisperLoom aktualisieren“).
- **Abgeschaltete OpenAI-Modelle** (TD-A4, wie Android `PrefsMigration` v8): Beim Laden und beim Lesen jeder Import-,
  Provisioning- oder Server-Datei gehen `stt.model`, `sttFallback.model`, `llm.model`, `llm.stageModels.*` und
  `llmFallback.model` mit Anbieter `openai` von `gpt-5-mini` → `gpt-5.6-terra`, `gpt-5-nano` → `gpt-5.6-luna`,
  `gpt-4o-transcribe`/`gpt-4o-mini-transcribe`/`whisper-1` → `gpt-transcribe` (auch datierte Snapshots). Idempotent, ohne
  neue `schemaVersion`; andere Anbieter und eigene Server bleiben. Maßgeblich ist der wirksame Anbieter: Eine Teil-Datei
  ohne `providerId` wird erst auf dem zusammengeführten Stand umgestellt (Gerät mit eigenem Server behält `whisper-1`).
  Ein fest gesetzter (Fest) Wert geht ebenfalls auf den Nachfolger, auch der vor dem Update in `policy-fixed.json`
  festgehaltene (die Datei wird beim Start neu geschrieben), dazu die Vorgabe-Werte in `policy.json`; Warnung bzw.
  Log-Eintrag `management.retired_model` mit `path` und `level` (`fixed`/`default`), nie mit Wert.
- **Teil-Dateien sind erlaubt.** Beim Import ersetzen die Felder der Datei die aktuellen Werte, fehlende Felder bleiben,
  wie sie sind. Objekte werden feldweise gemischt, Listen und einzelne Werte ganz ersetzt.
- **Keys stehen nie in Einstellungen oder Exporten.** Nur Provisioning-Dateien dürfen `secrets` enthalten.
- **Unbekannte Felder der obersten Ebene** (z. B. aus einer neueren Version) bleiben beim Import erhalten und werden
  wieder exportiert, ebenso unbekannte Felder in `desktop` und der ganze Abschnitt `android`. Unbekannte Felder
  innerhalb der übrigen Abschnitte (`stt`, `llm`, …) gehen verloren: neue Felder deshalb nur mit Standardwert und
  ohne Bedeutungswechsel einführen.
- Ein Import prüft die Werte streng (Tabelle unten). Bei einem Fehler wird nichts übernommen; die Meldung nennt
  den Pfad, z. B. `history.size: eine von 10, 25, 50, 100, 250, 500`.
- Das gilt auch für den Typ jedes bekannten Felds in `desktop` (samt App-Profilen): Text statt Zahl oder `null` lehnt die
  Datei ab. Unbekannte Felder gelten weiter.
- Ist `settings.json` beim Start der App zum Teil unlesbar, startet sie trotzdem. Im Abschnitt `desktop`
  fallen nur die unlesbaren Felder auf den Standard, der Rest der Datei gilt. Ist etwas anderes unlesbar oder die Datei aus einer
  neueren Version, gelten überall die Standardwerte. Vorher legt die App eine Kopie daneben, `settings.broken.json` bzw. mit Datum und
  Uhrzeit im Namen, und zeigt einen Hinweis. Lässt sich keine Kopie anlegen, startet sie auch, versucht es vor dem nächsten
  Speichern noch einmal und speichert ohne Kopie nichts. Die Kopie enthält alles aus der alten Datei, auch Zugangsdaten in
  `desktop.proxyUrl`; die App löscht sie nicht. `import`, `provision`, `export` und `join` brechen bei einem doppelten Feld in
  `desktop` oder einem unvollständigen Zeichen mit einer Meldung ab und lassen die Datei, wie sie ist.
- **Gelten nach einer unlesbaren Datei überall die Standardwerte** (auch bei einem doppelten Abschnitt), sperrt die App alle
  gespeicherten Keys samt Geräte-Token: Für welches Ziel sie eingegeben wurden, weiß sie dann nicht mehr. Jeder Key gilt erst wieder,
  wenn er neu kommt (Key-Feld, `key set`, `provision` mit `secrets`); bis dahin zeigt die App „kein Key“. Diktate gehen erst wieder
  hinaus, wenn der Key der Erkennung neu eingegeben ist, die Firma das Ziel festlegt, eine Änderung im Einstellungsfenster
  gespeichert oder eine Datei mit `engine` importiert wurde (in den letzten beiden Fällen ohne die gesperrten Keys). Die Sperre steht in `key-lock.json` im Datenordner, nur mit Namen, und gilt über
  Neustarts hinweg; lässt sie sich nicht schreiben, speichert die App auch keine Einstellungen. Geht die Datei danach erneut kaputt,
  sind auch die neu eingegebenen Keys wieder gesperrt. Wer `settings.json` aus der Kopie repariert zurücklegt, löscht
  `key-lock.json` bei beendeter App: Dann gelten die alten Keys wieder, und zwar für die Ziele, die jetzt eingestellt sind, auch die
  aus einem Import seitdem. Diese Ziele vorher prüfen. Einen von IT festgelegten Key bringt nur ein neues `provision` zurück.
- Eine Server-Adresse (`baseUrl`, auch bei eigenen Anbietern) zeigen die Vorschau und die Ausgabe von `import` ohne Zugangsdaten: Für Nutzer und Passwort steht `***`, für
  Abfrage und Fragment `?***`. Host, Port und Pfad bleiben sichtbar; steht irgendwo hinter dem Host noch ein `@`, fehlt auch der Pfad. Von einem Text, der keine
  http(s)-Adresse ist, bleibt nur `***`. Übernommen wird die ganze Adresse. Für den Proxy siehe [proxy.md](proxy.md).
- **„Übernehmen“ schreibt nur, was die Vorschau gezeigt hat.** Ergibt der Import inzwischen etwas anderes (Modus aktiviert,
  Key gespeichert, Einstellung oder Richtlinie geändert), erscheint zuerst die neue Vorschau; geschrieben wird erst beim
  nächsten Klick, frühestens nach einer Sekunde. Eine gehaltene Eingabetaste zählt nur einmal. Lädt die App ihre
  Einstellungen von außen neu (Befehl, Firmen-Abgleich mit neuer Richtlinie), verfällt die Vorschau.
- **Text aus der Datei** (Namen, Feldnamen, Anweisungen) erzeugt in Vorschau und Warnungen keine eigene Zeile: Umbrüche und
  verborgene Zeichen fallen weg, Leerraum am Stück wird ein Leerzeichen, jede Meldung der App beginnt mit „•“. Namen von Modi und Profilen sind dort auf 64 Zeichen
  gekürzt, die erste Zeile einer Anweisung auf 200. In der Liste der Änderungen steht ein langer Name ganz, wenn er sich erst
  hinter der Kürzung vom alten unterscheidet. Mehrere Leerzeichen am Stück stehen in der Liste als `\u0020`, ein Feldname mit
  Leerzeichen, Anführungszeichen oder Zeichen außerhalb von ASCII als JSON-Text. So sieht kein fremdes Feld aus wie ein
  echtes. Gespeichert wird der Name unverändert.
- **Fremde Dateien lenken keinen Key um.** Ändert ein Import `*.baseUrl`, `*.providerId` oder einen manuellen Proxy
  (`desktop.proxyMode`/`proxyUrl`) so, dass ein gespeicherter Key an ein neues Ziel ginge (anderer Host, auch über
  einen Fallback oder die Textverbesserung, die den Key erben; abgeschaltete Fallbacks zählen mit), zeigt die Vorschau
  die Zeile `secrets.<zugang>: gespeichert → gelöscht (neues Ziel …)` mit Warnung. Beim Übernehmen wird dieser Key
  gelöscht, bevor die Einstellungen gespeichert werden; nur neu eingeben, wenn man dem neuen Ziel vertraut. Bleibt der
  Host gleich, bleibt der Key.
  Bei `llm.providerId = "same"` zählt für den `llm`-Key die Adresse der Erkennung (dorthin schickt ihn „Verbindung testen“).
  Felder in `desktop` und `local` zählen in jeder Groß-/Kleinschreibung, wie die App sie liest.
- **Neue Ziele für Diktattext** nennt die Vorschau auch ohne Key („Diktate gehen künftig auch an …“): Erkennung,
  Textverbesserung und eingeschaltete Fallbacks. Die Antwort eines Textmodells wird eingefügt bzw. getippt.
- **Nur `*.providerId` in der Datei:** Fehlende Felder bleiben, also auch eine gespeicherte `*.baseUrl`. Der Zugang geht dann
  weiter an diesen Server und nicht zum genannten Anbieter. Vorschau, `import` und `provision` nennen dafür den Host. Soll
  das Ziel wechseln, `*.baseUrl` mitgeben (`""` = Server des Anbieters; `llm` und die Fallbacks
  übernehmen bei `""` aber die eigene Adresse eines anderen Zugangs mit demselben Anbieter).
- **Gerätebezogene Ziele** übernimmt ein Import nie: `stt.vocabularyFile` und `local.ollamaUrl` (Adresse der lokalen
  Textverbesserung), dazu `local.ollamaMaxContext` (hängt vom Grafikspeicher des Rechners ab). Ein Export enthält `stt.vocabularyFile` nicht.
- **W2, gerätebezogen:** `offline.customModels` (Dateipfade), `local.servers` (Ziele für Diktattext) und `local.textServer` übernimmt kein
  Import, kein Export enthält sie; nur das Provisioning setzt sie.
- **W2, `management`** (Firmen-Anbindung, Gerätezustand) übernimmt kein Import (Warnung „management … ignoriert“), kein
  Export enthält ihn, auch nicht in anderer Schreibweise (`Management`).
- **W2, `output.pressEnter`:** `true` übernimmt ein Import nur, wenn es schon `true` war; sonst kommt `false` an
  (`ImportPreview.EnterDisabled` enthält dann `output.pressEnter`), wie bei App-Profilen.
- **Eigene Modi (Vertrag Nachtrag V2):** Ein Datei-Import setzt `refine.customActive` und `desktop.profiles[].customActive`
  nie auf einen Modus, den dieselbe Datei neu anlegt oder ändert (Name, Anweisung oder Modell); es bleibt die bisherige
  Wahl (gibt es sie nach dem Import nicht mehr: `""`), dazu eine Warnung. `ImportPreview.CustomModeChanges` nennt neue
  und geänderte Modi mit Name und erster Zeile der Anweisung. Nur das Provisioning darf einen Modus vorgeben.
  Nachtrag V3: Ändert die Datei die Anweisung des aktiven Modus, bleibt er aktiv, mit der Warnung „Anweisung des aktiven
  Modus „<Name>“ wurde durch den Import geändert.“

## Felder

| Pfad | Typ | Standard | Bedeutung |
|---|---|---|---|
| `schemaVersion` | Zahl | `1` | Schema |
| `language` | Text | `"de"` | Erkennungssprache: `"auto"`, ISO-Code (2–3 Kleinbuchstaben) oder `"de+en"` (Deutsch + Englisch, CTR-273/W2-PFIX: gpt-transcribe bekommt `languages[]=de` und `=en`, alle anderen Erkenner erkennen selbst; wirksam ist die erkannte Sprache, sonst Deutsch) |
| `engine` | Text/null | `null` | `"online"` oder `"offline"`; null = noch nicht gewählt |
| `stt.providerId` | Text | `"openai"` | Anbieter der Erkennung (ID aus `providers.json`, mit Erkennung) |
| `stt.baseUrl` | Text | `""` | `""` = Basis-URL des Anbieters, sonst `https://…`; `http://` nur bei Anbietern, die es erlauben (eigener Server, Ollama), und nur zu privaten Adressen (LAN, VPN, Tailscale) |
| `stt.model` | Text | `""` | `""` = Empfehlung |
| `stt.readTimeoutSec` | Zahl | `0` | 0 = Standard, sonst 30–1800 |
| `stt.vocabulary` | Text | `""` | Kontext-Wörter, eins pro Zeile |
| `stt.vocabularyFile` | Text | `""` | Pfad einer Wortliste (`.md`, `.markdown`, `.txt`; andere Dateien liest die App nicht) — gerätebezogen: Import und Export lassen ihn weg, nur das Provisioning setzt ihn; Android ignoriert ihn |
| `sttFallback.enabled` / `.providerId` / `.baseUrl` / `.model` | | aus / `"openai"` / `""` / `""` | Ersatz-Erkennung |
| `llm.providerId` | Text | `"same"` | `"same"` = Zugang der Erkennung, sonst Anbieter mit Textmodell |
| `llm.baseUrl` / `llm.model` | Text | `""` | wie bei `stt` |
| `llm.stageModels.<stufe>` | Text | – | Modell je Stufe: `polish`, `beautify`, `summarize`, `prompt` |
| `llmFallback.enabled` / `.providerId` / `.baseUrl` / `.model` | | aus / `"openai"` / `""` / `""` | Ersatz-Textmodell |
| `refine.stage` | Text | `"off"` | Stufe beim Diktat: `off`, `polish`, `beautify`, `summarize`, `readable`, `prompt`, `instruct` („Nach Anweisung“, WD-MODES-CORE; gesperrt wie `prompt` → `polish`) (Altwert `paragraphs` = `polish`) |
| `refine.promptEnabled` | bool | `false` | Stufe „Prompt“ anbieten; schaltet auch „Nach Anweisung“ und die eigenen Modi frei |
| `refine.polishCleanup` | Text | `"plain"` | `plain`, `clean`, `readable` |
| `refine.summarizeForm` | Text | `"auto"` | `auto`, `prose` |
| `refine.paragraphsPolish` / `paragraphsBeautify` | bool | `true` | Absätze je Stufe |
| `refine.customModes` (WD-MODES-CORE) | Liste | `[]` | eigene Modi `{id, name, instruction, model}`: `id` a–z, 0–9, `-`, 1–32 Zeichen, eindeutig; `model` `""` = Modell der Stufe `polish`; keine Obergrenze; beim Import ganz ersetzt; unbekannte Felder eines Eintrags bleiben erhalten |
| `refine.customActive` (WD-MODES-CORE) | Text | `""` | ID des aktiven eigenen Modus, `""` = keiner (dann gilt `refine.stage`); Import: `""` oder vorhandene ID. Gesperrt (`promptEnabled` aus) gilt `refine.stage` |
| `refine.slots` (WD-MODES-CORE) | Liste | `["polish","beautify","prompt","instruct"]` | die 4 frei belegbaren Plätze: `polish`, `beautify`, `summarize`, `prompt`, `instruct` oder `custom:<id>`. Lesen: fehlt, keine Liste aus Texten oder nicht genau 4 → Standard; unbekannter Eintrag bzw. `custom:<id>` ohne Modus → Standard derselben Position; Doppelte erlaubt. Kein Import-Fehler, außer bei einem leeren Eintrag (`null`) |
| `refine.*` (unbekannt, WD-MODES-CORE) | | | unbekannte Felder in `refine` bleiben beim Lesen und Zurückschreiben erhalten (Vertrag contract-slots.md) |
| `share.stage` / `.polishCleanup` / `.summarizeForm` / `.hideFillers` | | `"off"` / `"plain"` / `"auto"` / `true` | Weg „Teilen“ (Android); Desktop speichert ihn nur |
| `polish.removeFillers` / `autoCapitalize` / `trailingSpace` | bool | `true` | Text-Regeln |
| `polish.customFillers` | Liste | `[]` | eigene Füllwörter, klein, ohne Duplikate |
| `polish.disabledFillers` | Liste | `[]` | abgeschaltete Wörter der eingebauten Liste |
| `offline.model` / `.accurate` / `.refine` / `.localLlmModel` | | `"small"` / `true` / `"local"` / `"gemma4_e2b"` | lokale Erkennung; `refine`: `local`, `online_local`, `skip` |
| `history.enabled` / `history.size` | bool / Zahl | `true` / `50` | Verlauf; Größe: 10, 25, 50, 100, 250, 500 |
| `serverModelsEnabled` | bool | `false` | Modellliste des Anbieters statt Katalog |
| `offline.model` (W2) | Text | `"small"` | zusätzlich `"custom:<name>"` = Eintrag aus `offline.customModels`; unbekannter Name ist ein Fehler |
| `offline.customModels` (W2) | Liste | `[]` | eigene Whisper-Dateien `{name, path}`; `name` eindeutig, nicht leer — gerätebezogen |
| `output.alwaysCopy` (W2) | bool | `false` | Text zusätzlich immer in die Zwischenablage |
| `output.pressEnter` (W2) | bool | `false` | Nach dem Einfügen Enter senden; ersetzt die Strg+Enter-Taste; Profile mit `pressEnter: null` erben es |
| `selection.hotkeyCombo` (W2) | Text | `"Ctrl+Alt+Shift+S"` | Kombi „Markierten Text verarbeiten“, `""` = aus. Name statt `hotkey`, weil kein Schema-Feld auf `key` enden darf. Migration (W2-SEL): eine gespeicherte `desktop.hotkeyRewrite` wird beim Laden hierher übernommen, solange hier noch der Standard steht; leer/ungültig galt als Standard |
| `selection.floatingButton` (W2) | bool | `false` | schwebender Knopf an der Markierung |
| `selection.ctrlRightClick` (W2) | bool | `false` | Strg+Rechtsklick auf die Markierung |
| `providers.custom` (W2) | Liste | `[]` | eigene Anbieter, siehe unten |
| `*.providerId` (W2-LOCAL) | Text | | zusätzlich `"custom:<id>"` (eigener Anbieter) und `"local:<name>"` (Eintrag aus `local.servers` dieses Geräts); ohne passenden Eintrag bzw. ohne passende Fähigkeit ein Fehler |
| `management.*` (W2) | | | Firmen-Anbindung, siehe unten; nie exportiert, nie importiert |

### Eigene Anbieter (`providers.custom`, W2)

| Feld | Typ | Standard | Bedeutung |
|---|---|---|---|
| `id` | Text | `""` | `[a-z0-9][a-z0-9_-]{0,31}`, eindeutig. Ein Zugang nennt den Eintrag mit `*.providerId = "custom:<id>"` |
| `name` | Text | `""` | Anzeige, nicht leer |
| `protocol` | Text | `"openai"` | `openai` (Erkennung + Text), `ollama` (Text), `elevenlabs` (Erkennung), `anthropic` (Text); ein Zugang ohne passende Fähigkeit ist ein Fehler |
| `baseUrl` | Text | `""` | `https://…`, `http://` nur zu privaten Adressen |
| `models` | Liste | `[]` | angebotene Modell-IDs; leer = Liste vom Server |
| `keyOptional` | bool | `false` | Zugang ohne Key erlaubt |

Keys der eigenen Anbieter liegen wie alle Keys im Secret-Store, aber **beim Eintrag**: Name = Anbieter-ID
`custom:<id>` (Windows `WhisperLoom:custom:<id>`). Ein Zugang mit `custom:<id>` nutzt immer Adresse und Key des
Eintrags, nie `*.baseUrl` oder den Key des Zugangs, und erbt keinen Key (W2-LOCAL). Lokale Server (`local:<name>`)
bekommen nie einen Key. Import: Ändert die Datei die Adresse eines Eintrags auf einen anderen Host, wird sein
gespeicherter Key wie bei K1 gelöscht (Warnung in der Vorschau). Provisioning: `secrets."custom:<id>"` speichert den
Key des Eintrags; ändert eine Provisioning-Datei (bzw. die Server-Konfiguration) die Adresse eines Eintrags oder entfernt ihn, ohne `secrets."custom:<id>"` mitzuliefern, wird der gespeicherte Key gelöscht (Warnung). Entfernt ein Import einen Eintrag, wird sein Key ebenfalls gelöscht. `allowedProviders`: `"custom"` gibt alle eigenen Anbieter frei, `"local"` alle lokalen Server,
einzelne Einträge auch direkt (`"custom:<id>"`, `"local:<name>"`).

### Firmen-Anbindung (`management`, W2)

| Feld | Typ | Standard | Bedeutung |
|---|---|---|---|
| `serverUrl` | Text | `""` | Firmen-Server ohne `/api/v1` ([server-api.md](server-api.md)); `""` = keiner |
| `deviceId` | Text | `""` | Geräte-ID vom Server (`d_…`) |
| `tenantName` | Text | `""` | Firmenname für „Einige Einstellungen verwaltet <Firma>“ |
| `state` | Text | `"none"` | `none`, `pending`, `approved`, `blocked`, `revoked` |
| `lastSync` | Zahl | `0` | letzter Abgleich, ms seit 1970 (UTC) |
| `keyMode` | Text | `"proxy"` | `proxy` oder `distribute` (vom Server) |
| `allowLeave` | bool | `true` | Nutzer darf die Anbindung lösen; einziges `management`-Feld, das Fest sein darf |
| `code` | Text | `""` | Firmencode, nur als Eingabe einer Provisioning-Datei; die App verwirft ihn nach dem Enrollment |
| `overrides` | Liste | `[]` | Vorgabe-Pfade, die der Nutzer geändert hat (siehe Richtlinie) |

Eine Provisioning-Datei bzw. die Server-Antwort darf nur `serverUrl`, `code` und `allowLeave` setzen; die übrigen
Felder sind Gerätezustand (Warnung, ignoriert). Das Geräte-Token liegt im Secret-Store unter `device`, nie hier und nie
in `secrets` einer Datei (Fehler).

## Abschnitte je App

| Abschnitt | Gehört | Andere App |
|---|---|---|
| `desktop` | Desktop: `uiLanguage` (`""`/`de`/`en`), `output`, `microphone` (gerätebezogen), `stageFontSize`, `stageDark` (Bühne „Dunkel für Beamer“, Standard `false` = folgt dem System), `proxyMode` (`system`/`off`/`manual`), `proxyUrl` (leer oder http(s)-URL mit Host; ein neuer ungültiger Wert lehnt die Datei ab, außer der Nutzer hat die Vorgabe durch eine eigene Adresse ersetzt: dann nur eine Warnung, `docs/proxy.md`; ein manueller Proxy bekommt nie die Windows-Anmeldung NTLM/Kerberos, nur der System-Proxy); Windows: `hotkeysEnabled`, `hotkeyHold`, `hotkeyToggle`, `hotkeyStage`, `hotkeyReinsert` (`Ctrl+Alt+Shift+V`), `hotkeyRewrite` (bis W2-SEL; wird beim Laden nach `selection.hotkeyCombo` migriert und entfernt), `insertMode` (`paste`/`type`/`clipboard`; `type` in Konsolen und Editoren mit Terminal tippt Zeilenumbrüche als Leerzeichen, sonst führte Umschalt+Enter die Zeile aus), `profiles` (App-Profile, siehe unten) | Android liest ihn nicht, speichert ihn beim Import und gibt ihn beim Export unverändert zurück |
| `local` | Desktop (`LocalSettings`): `ollamaModel`, `ollamaUrl` (gerätebezogen), `ollamaMaxContext` (Obergrenze für `num_ctx` der lokalen Ollama-Verbesserung, 4096–262144, Standard 16384, gerätebezogen), `backend` (`auto`/`cpu`), `idleMinutes`; W2: `textEngine` (`ollama` Standard, `bundled`, `server`), `bundledModel` (ID, `""` = Empfehlung), `servers` (Liste `{name, kind: stt\|text, baseUrl, model}`, gerätebezogen), W2-LOCAL: `textServer` (Name des Text-Servers bei `textEngine = "server"`, `""` = erster; gerätebezogen) | Android liest ihn nicht |
| `android` | Android-eigene Felder (Inhalt bestimmt die Android-App) | Desktop liest ihn nicht, zeigt ihn nicht in der Vorschau, prüft seine Werte nicht und gibt ihn unverändert weiter; doppelte Feldnamen, Feldnamen in anderer Schreibweise (`Language` statt `language`), halbe Zeichenpaare und riesige Hochzahlen (`1e99999999999`) lehnen auch hier die ganze Datei ab |

### App-Profile (`desktop.profiles`, Windows)

Liste von Objekten; gilt für Diktate per Tastenkürzel ins Zielfenster.

| Feld | Typ | Standard | Bedeutung |
|---|---|---|---|
| `name` | Text | `""` | Anzeige im Hinweis „Profil · Stufe“; `""` = Prozessname |
| `process` | Text | `""` | Prozessname mit oder ohne `.exe`, Groß-/Kleinschreibung egal (`OUTLOOK.EXE`); leer = Profil greift nie |
| `titlePattern` | Text | `""` | Regex auf den Fenstertitel (ohne Groß-/Kleinschreibung); `""` = jeder Titel; ungültig = Profil greift nie |
| `stage` | Text | `""` | Stufen-Schlüssel wie `refine.stage`; `""` = Standard-Stufe. Eine von IT gesperrte Stufe geht vor |
| `insertMode` | Text | `""` | `paste`/`type`/`clipboard`; `""` = `desktop.insertMode` |
| `pressEnter` | bool/null | `null` (W2; früher `false`) | Erben/An/Aus: `null` = `output.pressEnter`, `true` = An, `false` = Aus (ältere Dateien mit `false` bleiben „Aus“, gleiches Verhalten). Erben wird nicht geschrieben (Feld fehlt), weil ältere Versionen bei `null` den ganzen `desktop`-Abschnitt verwürfen. Ein Import macht ein bestehendes Profil nur sicherer: „Aus“ bleibt „Aus“, auch wenn die Datei Erben angibt. Nach dem Einfügen Enter senden. Ein Import übernimmt `true` nur für ein Profil, das es so schon gab; sonst kommt das Profil mit `false` an (Warnung in der Vorschau) und Enter gilt erst, wenn der Nutzer es im Profil selbst einschaltet |
| `floatingButton` | bool/null | `null` (W2-SEL) | Schwebender Knopf an einer Markierung in diesem Programm: `null` = wie `selection.floatingButton`, `false` = hier nie. `null` wird nicht geschrieben |
| `enabled` | bool | `true` | Profil aktiv |

Vorrang: ein Profil mit passendem `titlePattern` vor einem Profil nur mit `process`; unter gleich genauen das erste der
Liste. Der Stufen-Hotkey ändert die Stufe des passenden Profils (Vordergrundfenster bzw. Ziel des laufenden Diktats) und
speichert sie hier; ohne passendes Profil ändert er `refine.stage`.

### Update-Kanal (`desktop`, W3-CHAN)

Zwei weitere Felder im Abschnitt `desktop` (Seite „Allgemein“, Gruppe „Updates“):

| Feld | Typ | Standard | Bedeutung |
|---|---|---|---|
| `updateChannel` | Text | `"stable"` | `stable`/`beta`/`test`; Unbekanntes gilt als `stable`. Velopack-Kanal: `win`/`linux` (stabil, wie 1.0.0), `win-beta`/`linux-beta`, `win-test`/`linux-test` |
| `updatePrereleaseAuto` | bool | `false` | `false`: Die automatische Prüfung bietet nur stabile Versionen an, auch im Kanal Beta/Test. `true`: zusätzlich die Vorabversionen des gewählten Kanals (die höhere Version gewinnt) |

Die automatische Prüfung installiert nie eine niedrigere Version. Niedrigere Versionen und der Rückweg zu Stabil gehen nur
über „Version wählen …“ (Tray, Seite „Allgemein“) mit Rückfrage. `policy.updatesEnabled = false` sperrt auch Kanalwahl,
Schalter und Versionsliste. Ältere Versionen ignorieren beide Felder und geben sie beim Speichern unverändert zurück.

### Einstiegs-Tour (`desktop`, WD-TOUR)

Ein weiteres Feld im Abschnitt `desktop` (ohne eigene Zeile in den Einstellungen):

| Feld | Typ | Standard | Bedeutung |
|---|---|---|---|
| `tourSeenVersion` | Zahl | `0` | Zuletzt gesehene Version der Einstiegs-Tour; `0` oder fehlend = nie gesehen. Die App schreibt die aktuelle Tour-Version (derzeit `1`), sobald das Tour-Fenster schließt (durchgeblättert, übersprungen oder geschlossen). Gerätelokal: Export, Sync und Provisioning lassen das Feld weg, ein Import überschreibt den Wert dieses Geräts nicht |

Start von selbst: nach der ersten Einrichtung die ganze Tour; ist die Einrichtung schon erledigt und der Wert kleiner als
die Tour-Version der App (auch: Datei einer älteren Version ohne das Feld), fragt die App beim Start einmal „Neu: Tour
ansehen?“ und zeigt dann nur die neuen Schritte. Ältere Versionen ignorieren das Feld und geben es beim Speichern
unverändert zurück; unbekannte Felder daneben bleiben erhalten.

## Provisioning-Zusatz

Nur in Dateien für `WhisperLoom provision <datei>` (siehe [provisioning.md](provisioning.md)). Ein normaler Import
(Knopf in den Einstellungen, `WhisperLoom import`) ignoriert beide Abschnitte mit Hinweis. Ein Export enthält sie nie.

### `secrets`

Objekt Name → Key. Der Name ist

- eine **Anbieter-ID** (`"groq"`, `"openai"`, …): Der Key gilt für jeden Zugang, der nach dem Provisioning diesen
  Anbieter nutzt (Erkennung, Ersatz-Erkennung, Textmodell, Ersatz-Textmodell). `llm.providerId = "same"` braucht
  keinen eigenen Key. Nutzt kein Zugang den Anbieter, gibt es eine Warnung.
- oder ein **Zugangsname** `stt`, `stt_fallback`, `llm`, `llm_fallback` — hat Vorrang vor der Anbieter-ID, nötig
  z. B. für zwei eigene Server (`custom`) mit verschiedenen Keys.

Die Keys landen im Credential Manager (Windows, Ziel `WhisperLoom:<zugang>`), im Secret Service bzw. einer Datei mit
Rechten 600 (Linux) — nie in `settings.json`, nie in Logs oder Ausgaben.

### `policy`

| Feld | Typ | Wirkung |
|---|---|---|
| `lockSettings` | `true` / `false` / Liste | `true` sperrt alle Felder, die die Datei setzt, plus die gesetzten Keys (`secrets.<zugang>`); eine Liste sperrt genau diese Pfade (ein Abschnitt wie `"llm"` sperrt alles darunter); `false` nichts |
| `historyEnabled` | bool | Verlauf fest an bzw. aus; der Schalter ist gesperrt |
| `updatesEnabled` | bool | automatische Updates (`false` für IT-Verteilung); wertet die Update-Funktion aus |
| `allowedProviders` | Liste | nur diese Anbieter-IDs sind wählbar; Importe mit anderen Anbietern werden abgelehnt (abgeschaltete Fallbacks zählen nicht). Bei Anbietern mit fester Adresse ist auch eine `baseUrl` zu einem anderen Host ein Verstoß (Import und Einstellungsfenster); `custom` und `ollama` haben keine feste Adresse |

Gesperrte Felder sind im Einstellungsfenster ausgegraut („Ausgegraute Felder sind von IT festgelegt“), ein Import des
Nutzers lässt sie stehen (die Vorschau zeigt sie als „von IT festgelegt“), eine gesperrte Stufe ändern weder Hotkey
noch Tray noch `WhisperLoom stage`, gesperrte Keys nicht `WhisperLoom key set|delete` (Exit 1; ebenso bei unlesbarer
`policy.json`). Ersetzt ein Import einen
Abschnitt mit gesperrten Feldern durch einen Nicht-Objekt-Wert (z. B. `"desktop": 1`), bleibt der Abschnitt stehen.
Ein neues Provisioning ersetzt die Richtlinie vollständig. Die Sperren sind keine Sicherheitsgrenze (siehe
[provisioning.md](provisioning.md)).

Gespeichert wird die Richtlinie getrennt in `<Datenordner>/policy.json` (Felder `locked` als aufgelöste Pfadliste,
`historyEnabled`, `updatesEnabled`, `allowedProviders`; W2: `defaults` = Blatt-Pfad → Firmenwert); `status --json`
zeigt sie unter `policy`. W2-ENR: Daneben `<Datenordner>/policy-fixed.json` (Blatt-Pfad → Wert der festen Pfade zum
Zeitpunkt von Provisioning bzw. Abgleich); Start und Neuladen setzen diese Werte wieder ein, solange der Pfad Fest ist
(lokal geänderte `settings.json`). Fehlt die Datei oder ist sie nicht lesbar, behält die laufende App beim Neuladen ihren bisherigen
Stand; beim Start gilt dann `settings.json`, bis ein Abgleich oder `provision` die Datei neu schreibt. Hat darin ein Wert den falschen
Typ (z. B. eine Zahl bei `stt.vocabulary`), gilt beim Neuladen dasselbe, beim Start gelten die übrigen festen Werte. Fehlt nur der Wert
eines festen Pfads, oder ist einer unter `desktop` unlesbar, gilt für ihn `settings.json`. In diesen Fällen steht `policy.fixed restored=-1`
im Log, und der nächste Abgleich holt die ganze Konfiguration neu; ohne Firmen-Server hilft `provision`. Nur wenn ein Pfad unter
`desktop` oder `llm.stageModels` auch in `settings.json` fehlt, bleibt das unbemerkt, und es gilt der Standard. `management-cache.json` hält ETag, Proxy-Adresse und die letzte Server-Konfiguration
ohne `secrets`. Pfade der Sperre vergleichen ohne Rücksicht auf Groß-/Kleinschreibung (W2-C0: vorher umging
`desktop.ProxyMode` die Sperre `desktop.proxyMode`).

`<Datenordner>/device-server.txt` nennt den Firmen-Server, der das Geräte-Token ausgestellt hat: eine Zeile mit der Adresse, kein
Token und kein Firmencode. Ein Beitritt schreibt sie, „Firma verlassen“ löscht sie. Besondere Rechte bekommt sie nicht, es gelten die
des Datenordners wie bei `settings.json`. Gelesen wird sie nur, solange das Gerät nicht verbunden oder widerrufen ist:

| `device-server.txt` | Wirkung |
|---|---|
| nennt den Server aus `management.serverUrl` | Das Token gehört dazu, der Abgleich nutzt es. |
| fehlt oder ist leer | Ebenso, z. B. nach einem Beitritt mit einer älteren Version. |
| nennt einen anderen Server, auch nach einer Änderung von Hand | Das Token geht nicht hinaus, und der Abgleich löscht es nicht. Ein neuer Beitritt schreibt Datei und Token neu. „Firma verlassen“ löscht beides auf dem Gerät, meldet es beim Server aber nicht ab. |
| ist nicht lesbar | Wie ein anderer Server, bis sie wieder lesbar ist. |

## Richtlinie: drei Stufen

Quelle ist eine Provisioning-Datei oder der Firmen-Server (`GET /api/v1/config`, [server-api.md](server-api.md)); beide
liefern dasselbe Modell (`settings` + `policy`) und laufen durch `Provisioning.Plan`. Vom Firmen-Server übernimmt die App
aber nur die Felder aus dessen Katalog und eigene Anbieter; alles andere verwirft sie samt Stufe
([server-api.md](server-api.md), §3.3). Für eine Provisioning-Datei gilt diese Liste nicht.

| Stufe | `levels` | Wirkung |
|---|---|---|
| **Fest** | `"fixed"` | Wert aus der Datei (oder der aktuelle, wenn die Datei keinen hat), in der App ausgeblendet; die Seite zeigt nur „Einige Einstellungen verwaltet <Firma>“. Import, Hotkey, Tray, CLI ändern ihn nicht |
| **Vorgabe** | `"default"` | Wert aus der Datei (Pflicht), der Nutzer darf ändern. Seine Änderung gewinnt (`management.overrides`), bis „Auf Firmenvorgabe zurücksetzen“ |
| **Frei** | `"free"` | nichts zentral; ein Wert der Datei wird einmalig gesetzt wie bisher |

```json
{
  "refine": {"stage": "polish"},
  "desktop": {"proxyMode": "system", "hotkeyHold": "Ctrl+Win"},
  "policy": {
    "lockSettings": true,
    "levels": {"refine.stage": "default", "desktop.hotkeyHold": "default", "polish": "free"}
  }
}
```

- `policy.levels`: Objekt Pfad → Stufe; ein Abschnitt (`"llm"`) gilt für alles darunter. Unbekannter Pfad, unbekannte
  Stufe, Vorgabe ohne Wert in der Datei → Fehler, nichts wird übernommen.
- **`lockSettings` bleibt gültig** und bedeutet Fest (`true` = alle Pfade der Datei, Liste = genau diese). Ein Eintrag in
  `levels` geht `lockSettings` für denselben Pfad und alles darunter vor (im Beispiel: alles Fest außer
  `refine.stage`, `desktop.hotkeyHold` und `polish`).
- **Pfade ohne Stufe** sind Frei. Ein Server-Abgleich ohne Eintrag für einen früher festen Pfad gibt ihn frei; der Wert bleibt.
- **Tastenkürzel sind nie Fest** (jeder Pfad-Teil, der mit `hotkey` beginnt: `desktop.hotkey*`, `desktop.hotkeysEnabled`,
  `selection.hotkeyCombo`): gewünscht Fest → Vorgabe mit Warnung; unter einem festen Abschnitt (`"desktop"`) ebenso
  Vorgabe. Auch eine ältere `policy.json` mit gesperrtem Tastenkürzel sperrt es nicht mehr.
- **`management.*` ist nie Fest und nie Vorgabe** (Warnung, ignoriert), außer `management.allowLeave`, das Fest sein darf.
  `secrets.<zugang>` kann Fest, aber keine Vorgabe sein. Ein per Provisioning gesperrter Key bleibt bei seinem Server: Solange
  einer gespeichert ist, lehnt die App einen anderen Anbieter oder eine andere Adresse für diesen Zugang ab. Ein anderer
  Zugang mit demselben Anbieter ohne eigenen Key nutzt ihn weiter mit, bei einem Anbieter mit fester Adresse auch an eine
  selbst eingetragene. `allowedProviders` verhindert bei diesen Anbietern nur den fremden Server, nicht das Mitnutzen des Keys
  beim freigegebenen Anbieter.
- **User-Override:** Ein Vorgabe-Pfad, dessen Wert von der Vorgabe abweicht, steht in `management.overrides`
  (`ManagedDefaults.TrackOverrides`, nach eigener Änderung und Import). Eine neue Vorgabe setzt nur Pfade ohne Override.
  „Auf Firmenvorgabe zurücksetzen“ (`ManagedDefaults.Reset`, ein Pfad oder alle) setzt den Firmenwert und entfernt den
  Override. Ändert der Nutzer auf genau den Firmenwert zurück, ist es kein Override mehr.

## Migration

| Von | Nach | Schritt |
|---|---|---|
| 0 (ohne `schemaVersion`) | 1 | `refine.stage`/`share.stage` = `paragraphs` → `polish`; Füllwörter klein, getrimmt, ohne Duplikate; `schemaVersion: 1` |

Ein neues Schema bekommt einen weiteren Schritt in `SyncMigration`; die Tabelle hier wird mit erweitert.

## Befehle

```
WhisperLoom export <datei>              Einstellungen ohne Keys exportieren
WhisperLoom import <datei> [--dry-run]  Vorschau („change pfad: alt -> neu“, „locked …“,
                                        „change secrets.<zugang>: stored -> deleted (<ziel>)“) und übernehmen;
                                        Adressen ohne Zugangsdaten, sehen beide Werte gleich aus, steht ein Hinweis dahinter
WhisperLoom provision <datei>           Keys, Einstellungen, Richtlinie (IT)
```

Eine laufende Instanz lädt nach `import` und `provision` neu. Exit-Codes: 0 ok, 1 Datei ungültig, 2 Aufruf falsch.
