# Changelog

All notable changes to WhisperLoom Desktop. Format: [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
versions follow [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Changed
- **Text improvement that failed or changed nothing**: every way to dictate now says so, also on Linux and from the tray or
  command line, where only “Copied” appeared; the hint next to “Copied” names both. The stage view and the history no longer
  put “AI” on a raw text, they say “without AI”. If the AI returns the text unchanged, a short hint says so. The log notes
  it as `refineUnchanged`, never the text. Polish is now described as it works: punctuation and capitalisation, not typos or grammar.
- **New interface** (UX run 3, UX-1 to UX-6): settings regrouped into seven task pages (Dictation, Recognition, Text,
  Output, Connections, Privacy, System) plus Company, with search and a help button per page; setup, history, help,
  stage, version list, overlay, level pill, hints, selection button/picker and tray menu redrawn in the Loom look with an
  own stroke icon set. Every window follows the system theme including Windows high contrast and text size up to 225 %;
  all controls have accessible names, are reachable by keyboard and at least 24 × 24 px. No function was removed;
  existing settings files keep working. Design notes: `docs/design-system.md`, desktop exceptions: `docs/ux-exceptions.md`.
- Windows warnings and errors over other programs (not inserted, limit reached, dictation failed) stay until closed or
  the next dictation; version download shows percent, time left and Cancel; history asks before discarding an edit and
  has its own Delete button; history size is chosen with option buttons; messages say what to do (UX-6).

### Added
- **Largest context for local Ollama** (`local.ollamaMaxContext`, Text → Local → Advanced): upper limit for `num_ctx`,
  4096–262144 tokens, default 16384 as before; device-bound, an import does not take it over.
- **“What's next” after setup** (#46): the last setup page shows where WhisperLoom now runs (Windows: small taskbar
  sketch with the ^ arrow), that the tray icon opens the stage and its menu the settings, and whether WhisperLoom starts
  by itself (autostart on, off or not available; Linux with neutral wording). The stage has a labelled **Settings**
  button with a gear icon in its header.
- Company proxy: vocabulary (`keywords[]`) and “German + English” (two `languages[]`) now reach the upstream provider
  like with direct access (OpenAI gpt-transcribe, Mistral `context_bias[]`, ElevenLabs `keyterms`); strict field checks
  in the proxy. An own key stored (CLI `key set` or key field) while the company fixes the target is no longer sent to
  that target after leaving the company. Server README: lockout behind the same IP, precise note on forged
  `X-Forwarded-For` (W3-REST).
- Company server upgrade note (W3-REST): update the company server before the apps, otherwise without vocabulary /
  multiple languages. Against a 1.0.0 server the app retries a rejected recognition (`400 invalid_request`) once
  without `keywords[]` and with automatic language detection instead of “German + English”.
- **Next dictation while the text is being improved** (W3-NEXT): pressing the dictation hotkey (hold or toggle, Linux
  `toggle`) during the AI improvement now starts the next recording right away; the running dictation is still improved
  and inserted into its own window, results arrive in dictation order. Skip the improvement with a double-press (< 400 ms)
  or Esc (Windows). Deliberate deviation from Android (`docs/parity-exceptions.md`).
- **Update channels** (W3-CHAN): Stable, Beta and Test (Velopack channels `win`/`linux`, `*-beta`, `*-test`), setting
  „Update channel“ and „Install pre-releases automatically“ (default off: automatic updates stay stable), „Choose
  version …“ in the tray and on the General page to install any version, including a confirmed downgrade back to
  stable. Test builds only on manual trigger (`X.Y.Z-test.<run>.<branch>`), betas from tags `vX.Y.Z-beta.N`; the
  update source now reads up to 100 GitHub releases (Velopack's default only saw the latest 10).
- **`--help` / `-h`** (W3-PERF): print the command overview (exit 0) without starting the app; `help` still opens the
  help window. `build/pack.py` now runs `WhisperLoom --version` on the published binary before packing and stops if it fails.

### Fixed
- **No markers of the instruction in the text**: if the answer of the language model still contains the random marker of the
  request after clean-up, WhisperLoom discards it like an empty one. The fallback access or the local model takes over; without one, your text
  comes without AI, with the usual hint, and a selection stays as it is. A frame around a good text is only removed.
- **Privacy note names the program in the log**: help, settings and README now say that the log contains the name of the program
  the text goes into (Windows). It was already logged before; the text did not mention it. No window title and no path.
  The list is now marked as examples: the log also contains e.g. the mode, the model and character counts.
- **Log no longer contains the path of a model file**: some local text servers report the path of the model file as its name, which
  often includes the user name. The log now only contains the file name.
- **Log names the reason when a local engine does not start**: `sidecar.failed` with the program name and the error
  code of the system or the exit code of the program (`-` if unknown, e.g. after a timeout), also when WhisperLoom then
  continues with the CPU variant. No path and no user name.
- **Damaged local engine on Windows**: if the program file of the local recognition or text model is damaged, or one of its
  libraries is missing, Windows no longer opens an error window that holds up the start. WhisperLoom gets the error within
  seconds and switches to the CPU variant or reports it. Crashes are still reported by Windows.
- **Switching the provider** (setup and settings, all four accesses): address and API key now belong to the provider they
  were entered for. Before, switching from an own server to OpenAI kept the hidden server address, so dictations and the
  new key went to the old server, and a key entered during setup was sent to another provider if the server was dropped
  or setup was skipped. Switching back brings both back until the window closes or reloads. An own address you enter for
  a fixed provider (company proxy) still works; the pages now show where an access goes, also when it uses the address of
  another access. Deleting a key beside an unsaved address removes the saved one at once in the
  settings window (a newly entered key that still waits goes first, the stored one stays); setup says that it only goes when
  you finish. A key marked for deletion never goes to the new address, even if the key storage fails while saving. Saved
  settings are not rewritten. “Reset to company default” deletes a key that does not fit the default only once the reset is
  saved; if saving fails or the policy refuses it, the key is still there and the message says so. In setup, the reset also
  drops the model of the own server. Text improvement on a second own server (other host or port) without a key no longer gets
  the key of the recognition server: enter it there if both servers share one.
- **Import preview**: “Apply changes” writes only what the preview has shown; if the result differs by then (mode activated,
  key stored, setting or policy changed), the new preview appears first, and holding Enter does not apply it. If the
  app reloads its settings from outside, the preview expires and the file has to be chosen again. Names from
  the file can no longer add lines to the preview and are shortened there; they are stored unchanged. Differences in spaces
  only are visible in the list of changes. If two different addresses look the same there (hidden credentials, query or path, or
  another spelling), the line says so. A rejected file no longer claims that “Enter afterwards” was turned off.
- **Addresses that made the import crash**: a server address with an invisible direction character (`//` + U+202E) in a file
  or in the settings no longer ends the preview, `import` or `provision` with a crash; a message names the field. A proxy
  address with an IPv6 zone works again in both spellings (`%5`, `%255`), and a second host inside the zone is refused.
  For a refused proxy address, the settings window now names the usual mistake (`@` or `/` in the password, `%40` instead of the
  separating `@`). The message for HTTP 407 no longer shows what follows host and port. Messages about an unknown command or switch no longer
  repeat an address or a company code typed in the wrong place.
- **The same address elsewhere**: such an address no longer causes a crash in the fields for own servers and providers, in the company
  server or invitation link, in the access test or during a dictation either; it counts as unusable like any other wrong address. So does
  a name that cannot exist, e.g. with a full-width colon (`https://server：8000`): the fields refuse it now, before the call failed
  without a message. An address of this kind that is already saved stays until you change it, and files may still contain one.
- **Fixed values of the company**: if the stored value of a locked setting is missing or has the wrong type, the log says so and a device
  connected to a company server fetches the whole configuration again. Before, a value edited by hand applied without a trace, or the
  app did not start. If only clearing the history fails when the settings are reloaded, the sync still starts right away.
- **Company device token**: after the company has removed the device and `join` has connected it to another server, the new token no longer
  goes to the old server while the running app does not know the new settings yet.
- **Import and `provision` name the real target**: a file that only changes the provider leaves the saved server address in
  place, so dictations keep going to that server. Preview, `import` and `provision` now say so and name the host (never user
  name, path or key). How the file is read has not changed.
- **First setup keeps an active custom mode**: the preselected “Polish” no longer ends a custom mode that is already active. The
  step says which custom mode applies; picking any mode there, also “Off”, ends it.
- **Custom modes in the selection picker by keyboard** (Windows): the menu key or Shift+F10 on “Custom” opens the list, ↑/↓ move
  inside it, Enter picks the highlighted row of the list (before, it picked the row above it), Esc closes the list only.
- **Custom modes, loose ends**: the stage shows the “… · AI” label for a custom mode too, also when the default mode is Off.
  `reprocess` accepts custom modes (`custom:<id>`) and “By instruction”; without an argument it uses the mode that applies now.
  If IT has set the mode, the Modes page no longer lets you pick an active custom mode that would silently apply later.
- **Broken import files**: an empty list entry (`null`) in own modes, providers or other lists and half a character pair
  (`"\ud800"`), also in a field name, no longer crash the preview, `import` or `provision`; a message says what is wrong
  and nothing is imported. An answer of the company server with an empty entry in a known list is rejected as a whole. The same
  goes for a number with a huge exponent (`1e99999999999`).
- **Provisioning file with a policy path in other upper/lower case** (a path without a dot in `policy.levels`, e.g.
  `"Language"` instead of `"language"`): still rejected, but the message now names the policy path instead of a field in a second
  spelling. If the app rejects an answer of the company server for such a reason, the log names it
  (`import.rejected … verb=sync`).
- **Command line without access to the data folder**: `key`, `update` and `join` print a message and end with exit code 1
  instead of crashing; `export` no longer writes a file with default values in that case. A running app that cannot read its
  settings on `reload` keeps the current ones, and also the current policy: before, a policy that could not be read at that
  moment lifted all locks. `provision` no longer lists values it left out as `setting …`, and on a device managed by a company
  no longer announces the deletion of a key that stays. If `key set` stores the key but not its target, it says so.
- **Fixed values on `reload`**: if the app cannot read the stored values of fixed paths (`policy-fixed.json`) while it reloads,
  it waits up to a second and then keeps its current settings; `reload` answers `error`. Before, a value edited by hand in
  `settings.json` applied until the next full sync, although IT had fixed it. If the file is locked, damaged or missing, a device
  managed by a company fetches the values again at once. Starting the app has not changed.
- **Company server over `http://`**: `WhisperLoom join` and `WhisperLoom provision` now print the same warning as the setup
  wizard when the address is on a private network; both still go through. The example logon script no longer stops at `warn` lines in Windows PowerShell 5.1.
- **Settings window** (W3-PERF): Tab right after ↑/↓ in the sidebar no longer leaves nothing focused (focus returns to
  the sidebar); pre-built pages are no longer exposed to screen readers (UIA/AT-SPI) and never inherit the window's
  data for a moment; the Providers page reads its keys once instead of on every visit.
- **Command line in a console window** (Windows): commands such as `WhisperLoom --version` or `status` now show their output in
  the window they were started from; before, only redirected output arrived. Redirected output and pipes stay as they were. The
  prompt does not wait for the app, so the output can appear after it (`start /wait "" WhisperLoom …` waits).
- **Command line** (W3-FUND): redirected output (scripts, pipes) is now UTF-8 on Windows too; umlauts in `warn`/`error`
  lines no longer arrive as replacement characters.
- **Settings window after an import by command** (#94): when `import`, `provision` or `join` changes the settings while
  the settings window is open, the window reloads. Imported own modes, slots, app profiles and own providers are no
  longer lost with the next change, and a new policy applies at once.
- **Setup after an import by command**: when `provision`, `import`, `join` or a company sync changes settings or locks
  while setup is open, setup rebuilds itself. “Finish” and “Continue later” no longer write locked values or an old list;
  what you already entered stays unless it is locked or no longer fits, and a hint says so. A key saved for a server
  that is dropped no longer reaches another provider, a key that came with a new server does not go to an address you
  typed, and a key locked by IT is not replaced, and its access keeps its provider and address (also in the settings
  window). Another access with the same provider and no key of its own still uses that key, as before, even at an address
  you typed; for providers with a fixed address, `allowedProviders` only rules out the other server, not the shared key.
  With a slow key store, saving or deleting a key that is still running during the rebuild now counts as well: a deletion is
  no longer lost, and of several keys the one entered last applies. The answer of a slow key store also no longer mixes up
  servers, in setup and in the settings: a key belongs to the provider shown when you saved it, and deleting or “Test
  connection” does not touch a key that IT brought for another server meanwhile.
- **Company sync after a write error** (#98): if saving the company's settings fails, the next sync fetches them again
  instead of treating them as received. On a connected device the sync keeps running after an error instead of stopping
  until the restart, and the Company page shows the error, also for the sync right after a command. If the very first
  connection could not be saved, the sync starts as soon as you connect by hand, no longer only after a restart.
- **Switched-off history**: if deleting the old dictations fails, e.g. because a file is open, the next sync or saved
  setting tries again; before, they stayed until the next start.
- **`import`, `provision` and `join` next to an app running as administrator** (Windows): the command now warns that the
  app did not pick up the change; before, it ended without a word and the app could overwrite the change.
- **Key names** (#91): the tour and the “Process” button show shortcuts in the language of the interface (German “Strg”
  and “Umschalt”). The other named keys follow as well: Backspace, Insert, Home, End, Page Up/Down, the arrow keys, Caps Lock,
  Scroll Lock, Print Screen and the menu key. A “Process selection” shortcut that consists only of spaces is switched off; the
  settings, the tour and the help say so.
- **Help, tour and Linux guide** (#99) match the new menus and modes; the tour explains switching on “Prompt” before
  “By instruction”.
- **Company server** (#95): new variable `WL_CLIENT_IP_PROXIES` names a reverse proxy only for the client address (rate
  limits, sign-in lock), never for the sign-in header of `trusted_header`. The Compose example uses it with a fixed
  network (`172.30.0.0/24`), so failed sign-ins of one visitor no longer lock out everyone; `serve` warns on a
  non-loopback address when neither it nor `WL_TRUSTED_PROXIES` is set, and on a loopback address too if
  `WL_BASE_URL` is not local (reverse proxy on the same machine). Existing settings keep working.
- **Command line**: a command runs exactly once even if the last text was very long. Before, the answer became
  unreadable from roughly 15,000 characters on; `toggle`, `start`, `process-selection` and the window verbs were then
  sent up to 50 times (which could trigger many paid model calls), and `status --json` reported the running app as
  `{"running":false}`. If no readable answer arrives after sending, the CLI now says so (exit 1) instead of repeating
  the command.
- **Invalid proxy address** (WL-PROXY): an unusable `desktop.proxyUrl` (e.g. `C:\x`) no longer keeps the app from
  starting; the system proxy applies, with a notice and a log entry without the address. Import, provisioning and company
  configuration now reject a new invalid address like the settings window does.
- **Proxy spelling and stored keys** (FIX-PROXY): adding `http://` to an already used address (`proxy:3128` →
  `http://proxy:3128`) keeps the stored API keys; another host, port or scheme still removes them. User name and password in
  `desktop.proxyUrl` no longer appear in messages, import previews or the output of `import`.
- **Proxy shown and proxy used** (FIX-PROXYCRED): an address with an `@` after the host (`http://other:8080/@proxy:3128`) is
  invalid now; the import preview showed `proxy` while the app used `other`. If one is already stored, the system proxy
  applies, with a notice. If the proxy from `HTTPS_PROXY` answers 407, its user name and password no longer appear in the
  message, the history or the output of `update`; existing history entries are not changed.
- **Start with every accepted proxy address** (FIX-PROXYSTART): an address with user name, password and an invisible direction
  mark in the host name passed the check but kept the app from starting. With credentials in the address, the zone of an IPv6
  address (`[fe80::1%5]`) is no longer lost. Import previews show the host and port in use, also port 80 or 443 if the address
  names none, and only `/...` for anything behind them, because part of a password can end up there.
- **More unusable proxy addresses**: a stored text on which .NET itself fails (`///` followed by an invisible direction mark) no
  longer keeps the app from starting and no longer breaks the import preview. A stored SOCKS address without a port
  (`socks5://proxy`) counts as unusable, because every request failed with it: the system proxy applies, with a notice.
- **Broken `desktop` section in settings.json**: a duplicate field or half a character pair kept the app from starting, and one
  wrong type silently reset the whole section, including a locked proxy. Now only the unreadable fields use the default. If
  another part of the file is unreadable, all defaults apply as before. The app keeps a copy of the old file (`settings.broken.json`) and shows a notice. `import`, `provision`, `export`
  and `join` report a duplicate field in `desktop` or half a character pair and change nothing.
- **Import and provisioning** reject a file with a wrong type in `desktop` (e.g. text for `stageFontSize`) and name the field.
  Before, such a file was applied and silently switched the app to the system proxy, even if the proxy was locked.
- **Company server portal**: rejects a proxy address the app cannot use, e.g. with a `/` in the password, and says so next to
  the field. Host names with special characters must be written as `xn--…`. Before, every device rejected the whole
  configuration, including new locks. If a device rejects a
  configuration, its log now names the fields (`management.invalid_field`), never their values.
- **Company server, stored proxy addresses**: an address the portal rejects, saved by an older server or written in the
  configuration file, no longer reaches the devices and does not keep the server from starting. The log names company, group and
  field, never the address, and the portal shows a note next to the field. Everything else in the configuration applies,
  including new locks. If no address is left, the fixed “manual” mode is dropped as well; connected devices keep their
  last proxy, but it is no longer locked. This also affects a few spellings that worked so far, such as short
  IPv4 addresses and host names with special characters (write them as `xn--…`).
- **Company page**: shows when a background sync received an unusable configuration. After a failed “Connect” the form stays
  open with its message, also on the second attempt. Missing write access is reported instead of leaving the form busy, and
  “Sync now” and leaving the company report that the settings could not be saved. A company code that did not register the device itself no longer
  counts as the code of the registration.
- **Blocked device**: the block now also arrives if another part of the server's answer is damaged or the device is due for a
  new token at the same time. Error codes the contract does not define appear as `http_<status>` in the log and in `join`.
- **Command channel**: a command that fails unexpectedly gets an answer (exit 1) instead of a closed connection. A client that
  sends nothing is disconnected after 5 seconds. Quitting closes the connection of a command that is still running, and a
  second `quit` or an earlier error in the channel no longer keeps the app from exiting.
- **Company server with `local_only`**: the startup warning about a non-local `WL_BASE_URL` now also appears if a proxy is
  configured, and no longer suggests changing the address if a proxy is in front.
- **Tour**: the picture of the first step shows the tray icon and its menu instead of the Windows taskbar, so it fits Linux too.

### Security
- **Saved keys after unreadable settings**: if settings.json is damaged outside the `desktop` section, the defaults apply and the app
  no longer knows which server a saved key was entered for. It now locks all saved keys, also after saving and restarting, until
  you enter each one again. Dictation stays off until you enter the recognition key, save a change in the settings window, import a
  file that sets the recognition (`engine`) or the company sets the target. Before, the key went to the default provider after the next save and restart. A section that appears twice
  now counts as damaged too. If the app cannot copy the damaged file or store the lock, it saves no settings until that works,
  instead of replacing the file. Switching the mode by hotkey or tray then still works, but only until the app closes.
- **Keys stay with their server, also for fixed providers**: text improvement and the fallbacks without their own key take over the
  key of another access with the same provider only for the same server (scheme, host and port). Before, a provider such as OpenAI
  with a foreign address, e.g. from an imported file, got the recognition key. If you use such an address on purpose, enter the
  key there as well. If it is missing, the settings and the hint after a dictation say so.
- **Passwords in server addresses**: the import preview, `import` and `provision` no longer show user name, password or query
  of a server address (`baseUrl`, also of own providers); host and port stay visible. An unknown switch such as `--code=…` is
  named without its value.
- **Command channel on Linux**: the app uses `XDG_RUNTIME_DIR` for its socket only if the folder is private (own folder, rights
  700, no symlink). It never changes the rights of that folder; otherwise it uses its own fallback folder.
- **Command channel on Windows** (security audit F5, #90): the app creates its named pipe only if the name does not exist
  yet and keeps an instance of its own open at all times. If another program holds the name, the app serves nothing
  there, writes one log line (`ipc.listen.failed`) and retries every second. Before running a command it checks that the
  caller is the own account (`ipc.caller.rejected`). When the pipe belongs to someone else, the command line no longer
  crashes: commands that need the running app report that WhisperLoom is not running (exit 3); `toggle` and the others
  that can start the app report that it does not answer if the own app is already running (exit 1).
- **Command line output**: names and field names from a foreign file can no longer write control characters to the
  terminal, not even through characters such as “←” that some console code pages turn into a control byte (shown as “?”).
  Redirected output stays UTF-8, and `--json` is unchanged.
- **Malformed answers of the company server**: the app rejects an answer with duplicate fields, wrong types or missing
  required parts as a whole before it writes anything, and the next sync continues normally. Exceptions are fields it
  drops, including permitted `desktop` fields and whole sections of the wrong type. Before, such an answer could stop the
  sync until the restart or leave a half-written state; status 200 without a readable body counted as “unchanged”. A
  default of the wrong type is now rejected even if you changed that setting yourself; “Reset to company default” no
  longer fails on one that is already stored. If the first configuration after joining is unreadable, “Connect” with
  the same company code tries the sync again while the window is still open, instead of reporting that the device is
  already connected. After reopening it, leave the code field empty for that.
- **Company sync** (security audit F3): the app now takes only the settings the company server offers in its catalog
  (plus company-defined providers) from a sync. Everything else in the server's answer is dropped and the value on the
  device stays: the path of a local vocabulary file, own Whisper files, local servers, own modes and which one is
  active, app profiles, the update channel and unknown sections. The log counts dropped fields
  (`management.config … strippedFields=n`). A provisioning file applied on the device is not affected. Values a server set
  before this update stay on the device, and fixed ones stay locked until the company sends a new configuration; after
  that, check vocabulary file, own Whisper files, own modes, local servers, app profiles and the update channel of
  connected devices once. The server's sync interval counts up to one day.
- **Control characters** (security audit F7, #92): control characters and bidirectional formatting characters are removed
  from the text before it is typed, pasted or copied; line breaks and tabs stay, unusual line separators become a line
  break before the text rules and a space at the output. An AI answer of control characters only now counts as failed, so
  the fallback provider or the local model takes over. “Process again” stores an old raw text without them, copying an entry
  that consists only of them no longer reports “copied”, and the log counts them per dictation and insertion
  (`controlChars=n`, never the text).
- **Console protection** (security audit F6, #93): the protection for own modes in consoles (one line, no Enter) now also
  covers Git Bash, PuTTY, KiTTY, Alacritty, WezTerm, ConEmu, Tabby, Cursor and Windsurf/Devin. Two import warnings show
  the names of foreign modes without control characters.
- **Local companion processes** (security audit F8, #97): `whisper-server` and `llama-server` count as ready only if they
  hold their port themselves, and every request uses a new connection; the bundled text model accepts requests only with a
  random token per start.

## [1.0.0] – 2026-11-02

### Added
- **Company manager** (`server/`, self-hosted, Docker or systemd): multi-tenant web portal with device approval by
  company code, groups, a three-level policy per setting (Fixed / Default / Free), provider keys (distributed or proxy
  only), usage statistics and budget limits (`403 budget_exhausted`, no silent fallback), admins with optional
  two-factor sign-in (can be skipped and turned on later; an owner can require it), trusted-header sign-in, file mode,
  SSRF protection with port-exact allow list. Client API: `docs/server-api.md`.
- **Company connection in the app**: join by company code, link or provisioning file, config sync, the three policy
  levels in the settings UI, proxy access through the server; leaving drops all own keys pointed at the company.
- **New settings UI** after the Apple HIG design system, built-in **help** with illustrations and screenshots (F1, „?“).
- **Own providers and local models**: own OpenAI-compatible servers, local servers (LM Studio, llama.cpp,
  faster-whisper-server), own Whisper files, bundled llama.cpp text model.
- **Process the selection**: stage picker at the cursor, hotkey, button, Ctrl+right-click, tray, Linux verb.
- **Output and history**: reliable paste with clipboard restore in browsers/Electron, stage picker, Enter after insert
  as a setting.
- **Language „German + English“** (`de+en`, Android CTR-273): GPT Transcribe gets both languages (`languages[]`), all
  other services and the local model detect the language themselves; the detected language counts, otherwise German.
  Hint below the language choice, a separate one for the local model.
- **Vocabulary as word lists**: GPT Transcribe additionally gets `keywords[]` (terms with `<`, `>` or line breaks are
  dropped), Mistral gets `context_bias[]` (up to 100 terms, multi-word terms joined with `_`); free text is no keyword.
- With *Automatic*, the language detected by GPT Transcribe (`languages[0].code`, ISO 639-3 mapped to 639-1) now picks
  filler words and the refinement prompt; before, „auto“ stayed in effect.
- **Setup wizard** on first start: language, microphone with level test, recognition (cloud with key and
  *Check access*, or local with model download), stage, shortcut test (Windows) or desktop-shortcut guide (Linux),
  autostart, done. Skippable; run it again from the tray (*Setup …*) or with `WhisperLoom setup`. Steps locked by an
  IT policy are left out. Existing installations see the wizard once after updating (skip is enough).
- **Autostart switch**: Windows `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, Linux
  `~/.config/autostart/whisperloom.desktop`; current user only, no admin rights.
- CLI verb `setup`.
- **Packages and updates** (Velopack): per-user Windows setup without admin rights (`WhisperLoom-win-Setup.exe`,
  installs to `%LocalAppData%\WhisperLoom`), portable ZIP without updater for company distribution, Linux AppImage.
  Update check at start and daily, installed only after confirmation; off with `policy.updatesEnabled=false`.
  `WhisperLoom --version` and `WhisperLoom update [--feed <folder|url>]`.
- Release workflow (tag `v*` → tests → publish → `vpk pack` → GitHub release), unsigned by design;
  `docs/signing.md` explains signing by the company with `signtool`.
- **Windows extras:** last 10 dictations in the tray, hotkey *insert last again* (Ctrl+Alt+Shift+V), *reprocess* from
  the raw text with another stage (no audio kept), **app profiles** (process name, optional window-title regex → stage,
  output mode, Enter afterwards; the stage hotkey changes the active profile), **rewrite selection by voice
  instruction** (Ctrl+Alt+Shift+R; the selection is sent as a delimited data block, new desktop-only prompt DE/EN).
  CLI verbs `reprocess <stage> [<id>]`, `reinsert`, `recent-insert <n>`.
- Docs: bilingual `README.md`, `docs/proxy.md` (system proxy, PAC, manual, NTLM/Kerberos, `HTTPS_PROXY` on Linux),
  `docs/linux-shortcuts.md` (KDE, GNOME, Wayland/X11), `docs/signing.md`, `THIRD_PARTY.md`, this changelog.
- Windows input: hold, toggle and stage hotkeys with recorder and conflict warnings, focus-free overlay and level pill,
  paste with clipboard backup or direct typing.
- Local recognition with a whisper.cpp `whisper-server` sidecar (SHA256-pinned Vulkan and CPU builds), model
  downloads with resume and SHA256 check, Ollama for local text refinement, `bench` verb.
- Settings sync v1 (export/import compatible with Android) and IT provisioning with policy (`provision`, `import`,
  `export`).

### Changed
- **Retiring OpenAI models removed** (Android TD-A4): gpt-5-mini, gpt-5-nano (shutdown 2026-12-11), gpt-4o-transcribe,
  gpt-4o-mini-transcribe and whisper-1 (shutdown 2027-02-26) are no longer offered; new: GPT-5.6 Terra. Saved, imported,
  provisioned and company-set selections move to the successor when loaded (gpt-5.6-terra, gpt-5.6-luna, gpt-transcribe);
  other providers and own servers are left alone. A fixed company value is moved too and logged (path only).
- „German + English“ (`de+en`) is a new value of `language`: an older WhisperLoom rejects such a settings file on
  import and, if downgraded, would send `de+en` to the provider. Pick another language before downgrading.

### Note for testers of the 1.0.0 pre-release
The earlier 1.0.0 pre-release has the same version number and is **not** updated automatically. Uninstall it (or
delete the portable folder) and install this release once; settings stay in place.

### Performance
Measured with `desktop-perf-review` on one PC (Windows 11, 179 Hz), report: `docs/perf/2026-11-02-perf-review.md`.
- **Faster start**: release packages are compiled ReadyToRun (Linux additionally as composite; Windows without composite
  so the .NET runtime keeps Microsoft's signatures). Ready after start p50 ≈ 1.57 s → ≈ 1.0 s (979–1002 ms over
  several runs), window visible 1205 → 652 ms. Downloads grow by ≈ 8 MB (Windows) and ≈ 18 MB (Linux).
  ReadyToRun also re-writes `SkiaSharp.dll`, `HarfBuzzSharp.dll` and `CommunityToolkit.Mvvm.dll`, which drops their
  vendor signatures (see `docs/signing.md`).
- **Snappier settings**: pages are built once and reused, prepared in small steps right after the window opens, and the
  sidebar highlight shows before the page is attached. Clicking „Recognition“ the first time (page already prepared,
  ≥ 3 s after opening): first visible reaction 266 → 34 ms, longest UI-thread block 141 → 55 ms; the preparation itself
  blocks for up to ≈ 77 ms right after the window opens. Scroll position and opened „Advanced“ sections now stay when you
  switch pages.
- **Help illustrations** resolve brushes and pens once per theme instead of on every render (11 KB → 0.7 KB allocated
  per render).
- New verbs `settings` and `help` open the settings and the help window (also used for the measurements).

## [0.1.0-demo.1] – 2026-10-31 (demo pre-release)

### Added
- Core port of WhisperLoom for Android (3.9.5): providers, stages including Prompt, filler words, paragraphs, context
  words, fallback chain; prompt and provider parity checks against the Android sources.
- Avalonia app for Windows and Linux: tray, single instance with IPC and CLI (`toggle`, `start`, `stop`, `cancel`,
  `pause`, `resume`, `stage`, `status`, `show`, `quit`, `key`), stage view with zoom, settings in German and English,
  masked keys in the OS keyring, proxy, history, metadata-only logs, audio kept in memory only.
- CI build of `whisper-server` (whisper.cpp `b5454`) for win-x64 and linux-x64, Vulkan and CPU.

[Unreleased]: https://github.com/CTreitges/whisperloom-desktop/compare/v1.0.0...HEAD
[1.0.0]: https://github.com/CTreitges/whisperloom-desktop/compare/v0.1.0-demo.1...v1.0.0
[0.1.0-demo.1]: https://github.com/CTreitges/whisperloom-desktop/releases/tag/v0.1.0-demo.1
