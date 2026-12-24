# Proxy

WhisperLoom spricht nur HTTPS mit den Anbietern (Erkennung, Textverbesserung) und lädt Modelle bzw. den
Begleitprozess von Hugging Face und GitHub. Alles läuft über einen gemeinsamen HTTP-Client von .NET; welcher
Proxy gilt, stellst du unter **Einstellungen → Netzwerk → Proxy** ein. Lokale Dienste (whisper-server auf
127.0.0.1, Ollama) gehen nie über einen Proxy.

*English summary at the end.*

## Die drei Modi

| Modus | Einstellung | Wirkung |
|---|---|---|
| **System** (Standard) | `desktop.proxyMode = "system"` | Windows: Umgebungsvariablen, sonst die Proxy-Einstellungen des Benutzers (inkl. PAC/automatische Erkennung). Linux: nur Umgebungsvariablen. |
| **Aus** | `"off"` | direkt, ohne Proxy |
| **Manuell** | `"manual"` + `desktop.proxyUrl` | genau diese Adresse, z. B. `http://proxy.firma.local:3128` |

Eine manuelle Adresse ist leer oder beginnt mit `http://` bzw. `https://` und nennt einen Host. Die App prüft das
im Einstellungsfenster, beim Import, beim Provisioning und beim Abgleich mit dem Firmen-Server gleich: Eine Datei bzw.
Server-Konfiguration mit einer neuen ungültigen Adresse wird ganz abgelehnt (`desktop.proxyUrl: …`), der bisherige Stand bleibt. Hat der Nutzer die Vorgabe der Firma durch eine
eigene Adresse ersetzt, bleibt diese; die ungültige Vorgabe ist dann nur eine Warnung.

Steht schon eine unbrauchbare Adresse in `settings.json` (z. B. `C:\x`), startet die App trotzdem: Es gilt **System**, ein
Hinweis nennt den Fehler, und die Zeile „Proxy-Adresse“ in den Einstellungen zeigt ihn. Hat die Firma die Adresse fest
gesetzt, verweist der Hinweis auf die IT. Im Log steht
`proxy mode=manual used=system reason=invalid` (ohne Adresse: `reason=empty`, kein Hinweis), nie die Adresse selbst.
Schon gespeicherte Formen, die funktionieren (`proxy.firma.local:3128`, `socks5://proxy.firma.local:1080`), gelten weiter.
SOCKS braucht den Port: `socks5://proxy.firma.local` ist unbrauchbar, bisher scheiterte damit jeder Aufruf.

Gespeicherte API-Keys hängen am Proxy, nicht an der Schreibweise: Wer `proxy.firma.local:3128` zu
`http://proxy.firma.local:3128` ergänzt, behält sie. Bringt eine Datei oder die Firma einen anderen Host, Port oder ein anderes
Schema mit oder schaltet sie von **System** bzw. **Aus** auf **Manuell**, werden sie gelöscht. Adressen, die bisher nicht
funktionierten (`10.0.0.9:3128`, `proxy.firma.local` ohne Port), zählen dabei als neuer Proxy.

Nutzer und Passwort in der Adresse (`http://nutzer:passwort@…`) sendet WhisperLoom nicht an den Proxy. Meldungen
nennen beides nicht; Import-Vorschau und Ausgabe von `import` zeigen dafür `***`.

Ein `@` darf nur zwischen Zugangsdaten und Host stehen. In `http://proxy-a:8080/@proxy-b:3128` hielte man leicht `proxy-b` für
den Proxy, benutzt würde `proxy-a`; eine solche Adresse gilt als ungültig. `@`, `/`, `\`, `?` und `#` im Passwort gehören
kodiert in die Adresse (`%40`, `%2F`, `%5C`, `%3F`, `%23`), das `@` vor dem Host bleibt, wie es ist.

Die Import-Vorschau zeigt den Host und den Port, die die App benutzt. Fehlt der Port in der Adresse, steht dort 80 (`http://`) bzw.
443 (`https://`). Folgt dahinter noch etwas, zeigt sie dafür nur `/...`, denn dort kann ein Teil des Passworts gelandet sein:
`http://nutzer:1234/geheim%40proxy:3128` erscheint als `http://nutzer:1234/...`. Von einer Adresse, die die App nicht nutzen kann,
zeigt die Vorschau nur `***`, davor höchstens das Schema (`http://***`). Die Meldung zu HTTP 407 kürzt genauso.

Eine IPv6-Adresse mit Zone geht in beiden Schreibweisen, `[fe80::1%5]` und `[fe80::1%255]`. Die Zone zählt nur bei
Link-Local-Adressen (`fe80::…`), sonst lässt die App sie weg. Erlaubt sind Nummern und Namen wie `eth0` oder `eth0.100`, kein
zweiter Host. Eine Nummer, die selbst mit 25 beginnt, braucht `%25` davor: `[fe80::1%25251]` ist die Schnittstelle 251.

Per IT-Datei lassen sich beide Felder setzen und sperren (`docs/provisioning.md`, Pfade `desktop.proxyMode`,
`desktop.proxyUrl`).

Der Download-Client (Modelle, whisper-server) liest den Proxy beim App-Start. Nach einer Änderung die App einmal
beenden und neu starten; Erkennung und Text übernehmen ihn sofort.

## Windows

### System-Proxy und PAC
Im Modus **System** fragt .NET zuerst die Umgebungsvariablen (`HTTPS_PROXY`, `HTTP_PROXY`, `ALL_PROXY`,
`NO_PROXY`) ab. Sind sie nicht gesetzt, gelten die Proxy-Einstellungen des angemeldeten Benutzers – also das, was
unter *Einstellungen → Netzwerk und Internet → Proxy* steht bzw. per Gruppenrichtlinie verteilt ist:

- **Automatische Erkennung** (WPAD) und **Setupskript verwenden** (PAC-Datei, `http://…/proxy.pac`) werden
  ausgewertet; die PAC-Datei entscheidet je Ziel-Host.
- **Manuelle Proxyeinrichtung** samt Ausnahmen („Proxy nicht für lokale Adressen verwenden“, Ausnahmeliste) gilt
  ebenso.

Für Firmen-Laptops ist deshalb meist nichts einzustellen: Was der Browser (Edge/Chrome) nutzt, nutzt WhisperLoom auch.

### Anmeldung am Proxy: NTLM und Kerberos
WhisperLoom meldet sich beim Proxy mit dem **angemeldeten Windows-Konto** an (`CredentialCache.DefaultCredentials`).
Verlangt der Proxy `Negotiate` (Kerberos) oder `NTLM`, läuft das ohne Passwort-Eingabe – wie im Browser. Es wird
kein Proxy-Passwort gespeichert, und es gibt keines in den Einstellungen.

Proxys mit **Basic-Anmeldung** (Benutzername/Passwort) unterstützt die Oberfläche bewusst nicht. Notlösung: die
Umgebungsvariable `HTTPS_PROXY=http://benutzer:passwort@proxy:3128` setzen und den Modus **System** lassen. Das
Passwort steht dann im Klartext in der Umgebung des Benutzers – nur in Absprache mit der IT. Lehnt der Proxy es ab (HTTP 407),
nennen Meldung, Verlauf und Log weder Nutzer noch Passwort. Verlaufseinträge aus früheren Versionen können beides noch enthalten.

### Prüfen
1. Einstellungen → Erkennung → **Verbindung testen**. „Zugang funktioniert“ heißt: Proxy und Key passen.
2. Meldet die Prüfung „Netzwerkfehler“ oder HTTP 407 (Proxy-Anmeldung verlangt):
   - Modus **Manuell** mit der Adresse aus der PAC-Datei versuchen;
   - prüfen, ob die IT den Anbieter-Host freigegeben hat (Liste unten);
   - im Log (`%APPDATA%\WhisperLoom\logs`) stehen nur Fehlerklasse oder -code, nie Key oder Text.

## Linux

.NET liest unter Linux **keine** Proxy-Einstellungen von GNOME oder KDE und keine PAC-Dateien, nur die
Umgebungsvariablen. Im Modus **System** gelten:

| Variable | Bedeutung |
|---|---|
| `HTTPS_PROXY` / `https_proxy` | Proxy für HTTPS (alle Anbieter) |
| `HTTP_PROXY` / `http_proxy` | Proxy für HTTP |
| `ALL_PROXY` / `all_proxy` | Rückfall für beide |
| `NO_PROXY` / `no_proxy` | Ausnahmen, kommagetrennt; `.firma.local` mit führendem Punkt für Subdomains, keine `*` |

Kleinschreibung wird zuerst gelesen. Erlaubt sind `http://`, `https://`, `socks4://`, `socks4a://`, `socks5://`.

Damit die Variablen auch für den Autostart und für Tastenkürzel gelten (die nicht aus einer Shell starten), gehören
sie in die Sitzungsumgebung, z. B. für systemd-basierte Sitzungen (KDE Plasma, GNOME):

```ini
# ~/.config/environment.d/50-proxy.conf
HTTPS_PROXY=http://proxy.firma.local:3128
NO_PROXY=localhost,127.0.0.1,.firma.local
```

Danach ab- und wieder anmelden. Alternativ in WhisperLoom den Modus **Manuell** wählen – das wirkt unabhängig von
der Umgebung.

Kerberos am Proxy ist unter Linux möglich, wenn ein gültiges Ticket vorliegt (`kinit`) und die GSSAPI-Bibliothek
installiert ist (`krb5`); das haben wir nicht getestet. NTLM unter Linux wird nicht unterstützt.

## Freizugebende Hosts (Firewall/Proxy)

| Zweck | Host |
|---|---|
| Erkennung/Text je nach Anbieter | `api.openai.com`, `api.groq.com`, `api.anthropic.com`, `api.mistral.ai`, `api.elevenlabs.io`, `generativelanguage.googleapis.com`, `openrouter.ai`, `api.deepseek.com`, `api.together.ai`, `api.deepinfra.com`, `ollama.com` |
| Lokale Modelle | `huggingface.co` (leitet auf dessen CDN weiter) |
| Begleitprozess whisper-server, Updates | `github.com` und `objects.githubusercontent.com` / `release-assets.githubusercontent.com` |

Nur die Hosts der tatsächlich genutzten Anbieter sind nötig. Mit `allowedProviders` in der IT-Datei lässt sich die
Auswahl in der App passend einschränken.

## English summary

- **Settings → Network → Proxy**: *System* (default), *Off*, or *Manual* (`http://host:port`). Local services
  (whisper-server, Ollama) never use a proxy. Restart the app after changing the proxy so model downloads pick it up.
- A manual address must be empty or an `http://`/`https://` URL with a host. Imports, provisioning files and company
  configurations with a new invalid address are rejected, the previous state stays. Exception: if the user has replaced the
  company default with an own address, that address stays and the invalid default is only a warning (`provision` exits
  with 0). If an unusable address is already stored, the app starts with the system proxy, shows a notice and logs
  `proxy … reason=invalid` without the address. A stored SOCKS address (`socks5://host:1080`) keeps working, but needs a port.
- Stored API keys belong to the proxy, not to its spelling: changing `proxy.company.local:3128` to
  `http://proxy.company.local:3128` keeps them; a file or company configuration with another host, port or scheme deletes
  them. User name and password in the address are never sent to the proxy; messages omit them, import previews show `***`.
  An `@` is only allowed between the credentials and the host; encode `@`, `/`, `\`, `?` and `#` inside a password (`%40`, `%2F`,
  `%5C`, `%3F`, `%23`). Import previews show the host and port the app uses (80 or 443 if the address names no port), and only
  `/...` for anything behind them, because part of a password can end up there. An address the app cannot use appears as
  `***` only, at most with its scheme (`http://***`). The message for HTTP 407 is shortened the same way.
- An IPv6 address with a zone works in both spellings, `[fe80::1%5]` and `[fe80::1%255]`. The zone only counts for link-local
  addresses (`fe80::…`) and is dropped otherwise. Numbers and names such as `eth0` or `eth0.100` are allowed, no second host.
  A number that itself starts with 25 needs `%25` in front: `[fe80::1%25251]` is interface 251.
- **Windows, System mode**: environment variables first, otherwise the user's proxy settings, including PAC scripts and
  automatic detection (WPAD). Proxy authentication via **NTLM/Kerberos uses the signed-in Windows account** — no
  password is stored. Basic auth only through `HTTPS_PROXY=http://user:pass@host:port` (plain text, ask your IT). If the
  proxy rejects it (HTTP 407), messages, history and log omit both; history entries from earlier versions may still contain them.
- **Linux**: only environment variables (`HTTPS_PROXY`, `HTTP_PROXY`, `ALL_PROXY`, `NO_PROXY`, lower case checked
  first); GNOME/KDE proxy settings and PAC files are not read. Put them in `~/.config/environment.d/*.conf` so autostart
  and desktop shortcuts see them, or use *Manual* mode.
- Hosts to allow are listed in the table above.

<!-- Doku: learn.microsoft.com/dotnet/api/system.net.http.httpclient.defaultproxy (abgerufen 2026-11-01). -->
