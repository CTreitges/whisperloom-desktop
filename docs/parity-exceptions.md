# Paritäts-Ausnahmen

Bewusste Abweichungen des Desktop-Ports von Android, je Prüfskript ein Abschnitt. Jede Zeile braucht eine
Begründung; ungenutzte Zeilen sind ein Fehler.

## Prompts

Geprüft von `tools/check_prompt_parity.py`. Fragment exakt wie in der Ausgabe des Skripts; Seite `android` = nur in
`api/RefinePrompt.kt` oder `select/RewritePrompt.kt`, `desktop` = nur in `src/WhisperLoom.Core/Prompts/`.

| Fragment | Seite | Begründung |
|---|---|---|

Hinweis: Seit Android 4.0.0 gibt es hier keine Ausnahme mehr; auch die Umschreiben-Vorlage wird gegen
`select/RewritePrompt.kt` geprüft. Die Vorlagen schreiben den Begrenzer als `{{b}}` und den Auftrags-Block eigener Modi
als `{{TASK}}`; das sind Nähte wie Kotlin `$b`, `PromptMarkers.wrap(…)` und der Platzhalter `{b}` in `RewritePrompt.kt`.

## Anbieter

Geprüft von `tools/check_provider_parity.py` (`ProviderCatalog.kt` ↔ `src/WhisperLoom.Core/Api/providers.json`).
Schlüssel: `<id>.<feld>`, `<id>.<sttModels|llmModels>[<modell>].<feld>`, `<id>.<sttModels|llmModels>.order`, `<id>`,
`providers.order`, `catalogDate`.

| Unterschied | Begründung |
|---|---|

## Funktionen

Bewusst nicht portierte Android-Funktionen ohne eigenes Prüfskript (Test-Fälle dazu: `docs/test-mapping-*.md`).

| Android | Begründung |
|---|---|
| CTR-273 „Sprache je Widget“ (`WidgetProfile.language`, `TranscriptionEngine.transcribe(language = …)`, Profil-Editor; Tests `WidgetProfileTest.dieSpracheUeberstehtDenRoundtrip`, `WidgetProfileTest.eineSpracheAusJsonNullIstWieDieApp`, `VoiceTaskPipelineFactoryTest.dieSpracheDesWidgetsGehtAnDieErkennungSonstDieDerApp`, `VoiceTaskPipelineFactoryTest.widgetMitAutoLaesstDieSpracheWeg`, `TranscriptionEngineTest.eigeneSpracheGewinntGegenDieDerApp`) | Der Desktop hat keine Widgets (Sprach-Command/Claude-Code-Widget sind Android-Startbildschirm-Funktionen). Die Sprache kommt je Diktat über `DictationRequest.Language` an die Pipeline, ein Override ist damit schon im Vertrag; App-Profile (W2/P5b) haben eine eigene Stufe, aber keine eigene Sprache — nicht Gegenstand von W2-PFIX. |
| CTR-273 Wörterbuch-Hinweis „Geht als Wortliste an Mistral …“ (`DictionaryScreen`, Test `MainFlowTest.kontextFeldNenntBeiMistralDieWortliste`/`kontextFeldSagtBeiOpenRouterDassNichtsMitgeschicktWird`) | Die Desktop-Seite „Erkennung“ zeigt unter „Kontext-Wörter“ keine anbieterabhängigen Hinweise (auch nicht für ElevenLabs/OpenRouter); es gibt also keinen Text, der anzupassen wäre. Die Mistral-Notiz im Katalog (`providers.json`) nennt die Wortliste. |
| CTR-273 Hilfe-Zeile `help_s5_mixed` (Offline + „Deutsch + Englisch“) | Hilfe-Views/Assets gehören W2-HELP (PR #26); der Offline-Hinweis steht direkt unter der Sprachauswahl (`Language_deEnOffline`). |

## Verhalten: Diktat-Taste während der Verbesserung (W3-NEXT)

Bewusste Abweichung vom Android-Verhalten (`RefineSkip.kt`: Taste während der Verbesserung = sofort ohne KI). Entscheidung
Christof 02.11.2026 (Vorfall: das nächste Diktat sollte starten, eingefügt wurde der Rohtext des vorigen).

| Android | Desktop | Begründung |
|---|---|---|
| Taste während der Verbesserung = Verbesserung überspringen, Rohtext einfügen | Taste (Halten oder Umschalten, Linux `toggle`) startet sofort die nächste Aufnahme; das laufende Diktat wird fertig verbessert und eingefügt. Ausgaben streng in Diktat-Reihenfolge, jedes ins eigene Ziel, eigener Verlaufseintrag | Am Desktop folgt das nächste Diktat oft Sekunden nach dem Stopp; der Druck meint dann „weiter diktieren“, nicht „überspringen“ |
| — | Überspringen per Doppeldruck (zweiter Druck < 400 ms nach dem Druck, der die neue Aufnahme gestartet hat: Aufnahme verworfen, nichts gesendet) oder Esc (nur Windows, nur solange eine Verbesserung läuft, Esc wird dann geschluckt) | Der Ausweg bleibt, ohne die häufige Bedienung zu stören; Linux hat keinen globalen Hook, dort nur der Doppeldruck über `toggle` |

## Verhalten: Key-Vererbung an die Textverbesserung (WL-SCHLUESSELZIEL)

Wer welchen Key erbt, entscheiden beide Plattformen gleich: nur bei leerer Adresse oder gleichem Schema, Host und Port, auch bei
festen Anbietern (Android #93, Christof 24.12.2026: „Nur beim selben Server“).

| Android | Desktop | Begründung |
|---|---|---|
| Fehlt der Key deshalb, kommt der Rohtext mit der Fehlermeldung des Servers | Eigener Hinweis nach dem Diktat, bei der Markierung, beim Umschreiben und im Verlauf (`RefineNotice.RawNoKey`, bei HTTP 401 oder 403; bei lokaler Erkennung ohne Anfrage, wenn der Online-Zugang gefragt war und kein lokales Textmodell einspringt). In den Einstellungen steht unter dem Anbieter, für welchen Server der Key fehlt (`Key_MissingHere`) | Sonst fällt die Textverbesserung nach dem Update aus, ohne dass jemand sieht, was zu tun ist |
| Bei einem festen Anbieter mit fremder Adresse steht immer eine Warnung mit dem Host (`sec_foreign_server`); ein Nutzerteil in der Adresse wird abgelehnt | Der Server steht nur im Hinweis auf den fehlenden Key und in der Import-Vorschau; ein Nutzerteil ist erlaubt | Bestand, offen |

## Verhalten: Stufen-Auflösung und Ollama-Kontext (TS-WSTUFEN)

Entscheidung Christof 11.11.2026: Das sichtbare Verhalten der App gilt. Android bleibt in einem eigenen Todo.

| Android | Desktop | Begründung |
|---|---|---|
| `Prefs.refineMode`: gespeichertes „readable“ ergibt `RefineMode.READABLE` | `SettingsAccess.DictationStage` (einzige Auflösung, App und Core) ergibt bei „readable“ Glätten (`Polish`); „Lesbar“ entsteht nur über die Bereinigung `PolishCleanup.Readable` | Die App zeigte schon immer Glätten. Das wirksame `Refinement` ist in allen 432 Kombinationen gleich (Tabellentest `DictationStageTableTest`), weil `Refinement.Of` beide Werte gleich behandelt |
| Ollama `/api/chat` ohne `options.num_ctx` | `options.num_ctx` passend zur Länge: Zweierpotenz ≥ ⌈(System+Nutzer)/3⌉ + ⌈2·Nutzer/3⌉ + 256, mindestens 4096, höchstens 16384 (`OllamaApi.NumCtx`; lokal einstellbar über `local.ollamaMaxContext` bis 262144) | Ohne den Wert kürzt Ollama still auf seinen Standard-Kontext (unter 24 GiB VRAM 4k). Lange Diktate gingen dann abgeschnitten an das Modell |
| `done_reason`/`finish_reason` „length“ → `RefineRejectedException` | `RefineTruncatedException` (Unterklasse); das Diktat-Log nennt `refineErrorClass=RefineTruncatedException` | Das Log zeigte bisher nur `refineSkipped=True` ohne Grund. Es bleibt bei Metadaten, ohne Text |

## Verhalten: Steuerzeichen im Ausgabetext (Sicherheits-Audit F7)

Aus dem Sicherheits-Audit vom 09.12.2026 (Befund F7). Android ist dazu nicht geprüft und bleibt, wie es ist.

| Android | Desktop | Begründung |
|---|---|---|
| Nicht geprüft (das Audit hat den Ausgabeweg der Tastatur nicht auf Steuerzeichen gelesen) | `OutputText.Clean` auf Rohtext und KI-Antwort vor den Regeln (`DictationPipeline`), dazu an den Ausgabe-Stellen der App (`TextInserter`, `ClipboardOutputSink`, `FileOutputSink`, Kopieren aus dem Verlauf, Kopier-Knöpfe der Bühne): C0- und C1-Steuerzeichen samt NUL und DEL entfallen (Zeilenumbruch und Tab bleiben), ebenso die 12 Bidi-Steuerzeichen; U+000B, U+000C, U+0085, U+2028 und U+2029 werden vor den Regeln zum Zeilenumbruch, an den Ausgabe-Stellen zum Leerzeichen (`OutputText.CleanForOutput`: dort kommt keine Regel mehr, ein neuer Umbruch wirkte in einer Konsole wie Enter). Eine KI-Antwort nur aus Steuerzeichen gilt als leere Antwort, Ersatz-Zugang bzw. lokales Modell springen ein. Das Log nennt je Diktat und je Einfügung die Zahl der Steuerzeichen (`controlChars`), nie den Text | Am Desktop geht der Text als Tasten oder über die Zwischenablage in fremde Fenster, auch in Terminals. Dort können einzelne Steuerzeichen wie Enter wirken; Bidi-Steuerzeichen lassen Text anders aussehen, als er ist |
