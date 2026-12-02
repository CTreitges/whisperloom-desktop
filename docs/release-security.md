# Release-Lieferkette

Stand 2026-12-02 (Kompass 01a1ca1a-9607). Was der Workflow `.github/workflows/release.yml` gegen Manipulation tut, wie
man einen Download prüft und welche zwei Repo-Einstellungen nur der Repo-Inhaber setzen kann.

## Was der Workflow tut
| Schutz | Wo | Wirkung |
|---|---|---|
| Actions per Commit-SHA gepinnt | alle Workflows | Ein umgehängter Action-Tag ändert den Build nicht |
| Restore gegen `packages.lock.json` | `ci.yml` (`dotnet`, `publish`), `build/pack.py` (`restore_cmd`) | Eine geänderte Abhängigkeit bricht den Build ab (NuGet `--locked-mode`); `RuntimeIdentifiers` in `Directory.Build.props` hält die Release-RIDs im Lockfile |
| `SHA256SUMS` | Job `checksums` (auch im Probelauf jedes PRs), Release-Asset | Prüfsumme jeder Datei des Releases |
| Herkunftsnachweis (SLSA-Provenance, Sigstore) | Job `release`, `actions/attest` mit `subject-checksums` | Bindet jede Datei aus `SHA256SUMS` an Repo, Workflow, Commit und Lauf; `id-token: write` nur in diesem Job |

Nicht abgedeckt: Code-Signatur (`docs/signing.md`), Velopack prüft beim Update keine Attestation (es lädt aus dem
GitHub-Release; dort schützen Immutable Releases die Dateien). Das Lockfile deckt nur PackageReferences ab: Runtime-,
Crossgen- und AspNetCore-Packs (PackageDownload) und das vpk-Tool (`dotnet-tools.json`, nur Version) prüft NuGet über
die Paketsignatur, nicht über einen Hash. `SHA256SUMS` selbst ist nicht attestiert: Hauptweg ist
`gh attestation verify` je Datei; `sha256sum -c` schützt vor kaputten Downloads.

## Download prüfen
```bash
# Prüfsummen der heruntergeladenen Dateien (--ignore-missing: nicht geladene Dateien überspringen)
sha256sum -c SHA256SUMS --ignore-missing
# Herkunft einer Datei (GitHub CLI): gebaut von diesem Repo in GitHub Actions?
gh attestation verify WhisperLoom-win-Setup.exe -R CTreitges/whisperloom-desktop
# Bei Immutable Releases zusätzlich: Release unverändert, Datei gleich dem Asset
gh release verify v1.2.3 -R CTreitges/whisperloom-desktop
gh release verify-asset v1.2.3 WhisperLoom-win-Setup.exe -R CTreitges/whisperloom-desktop
```

## Repo-Einstellungen (nur Christof)
Diese zwei Schalter stellt der Workflow nicht selbst um.

1. **Immutable Releases:** Repo → **Settings** → Abschnitt **Releases** → **Enable release immutability**.
   Gilt für künftige Releases. Nach dem Veröffentlichen sind Assets und Tag gesperrt; Titel, Notizen, Pre-Release- und
   „Latest“-Markierung bleiben änderbar. Ein Release kann weiter gelöscht werden, sein Tag-Name ist danach aber nicht
   wiederverwendbar. Passt zum Ablauf: stabile Releases entstehen als Entwurf (bis zum Veröffentlichen änderbar),
   Beta/Test haben eindeutige Versionen (Test mit Laufnummer), alte Test-Releases lassen sich weiter löschen (README,
   Velopack-Grenze von 10 Releases).
2. **Tag-Schutz:** Repo → **Settings** → **Rules** → **Rulesets** → **New ruleset** → **New tag ruleset**;
   Name z. B. „Release-Tags“, Enforcement **Active**, Target tags → **Include by pattern** `v*`;
   Regeln **Restrict deletions**, **Block force pushes** und **Restrict updates** (ein Tag `vX.Y.Z` lässt sich dann weder
   löschen noch auf einen anderen Commit setzen). **Restrict creations** nicht setzen, sonst kann der Release-Workflow
   bzw. ein Push des Tags keinen neuen `v*`-Tag anlegen.

Quellen (abgerufen 2026-12-02): docs.github.com „Immutable releases“, „Preventing changes to your releases“,
„Verifying the integrity of a release“, „Creating rulesets for a repository“, „Available rules for rulesets“;
github.com/actions/attest README v4.2.2.
