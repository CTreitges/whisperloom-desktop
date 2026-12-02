"""SHA256SUMS für die Release-Dateien schreiben und prüfen (Lieferkette, Kompass 01a1ca1a-9607).

Aufruf: python build/checksums.py --write <Releases-Ordner>   → <ordner>/SHA256SUMS
        python build/checksums.py --verify <Releases-Ordner>  → Exit 1 bei geänderten, fehlenden oder ungelisteten Dateien

Format wie `sha256sum` (Hex, zwei Leerzeichen, Dateiname; nur LF), damit Nutzer mit `sha256sum -c SHA256SUMS` prüfen
können und `actions/attest` die Datei als `subject-checksums` liest.
Doku: github.com/actions/attest README v4.2.2 „subject-checksums“ (abgerufen 2026-12-02); man7.org sha256sum(1).
"""
from __future__ import annotations

import argparse
import hashlib
import sys
from pathlib import Path

NAME = "SHA256SUMS"


def _files(folder: Path) -> list[Path]:
    # nach Namen sortiert (WindowsPath vergleicht ohne Groß-/Kleinschreibung); Punktdateien lädt
    # gh release create (Releases/*) nicht hoch, also auch nicht listen
    entries = sorted((p for p in folder.iterdir() if p.name != NAME and not p.name.startswith(".")),
                     key=lambda p: p.name)
    if any(not p.is_file() for p in entries):
        raise ValueError(f"{folder}: nur Dateien erwartet, Unterordner gefunden")
    if not entries:
        raise ValueError(f"{folder}: keine Dateien")
    return entries


def _digest(path: Path) -> str:
    h = hashlib.sha256()
    with path.open("rb") as f:
        for block in iter(lambda: f.read(1 << 20), b""):
            h.update(block)
    return h.hexdigest()


def write(folder: Path) -> Path:
    lines = [f"{_digest(p)}  {p.name}\n" for p in _files(folder)]
    target = folder / NAME
    target.write_bytes("".join(lines).encode("utf-8"))
    return target


def verify(folder: Path) -> list[str]:
    """Probleme als Text; leer = alles stimmt."""
    listed: dict[str, str] = {}
    for line in (folder / NAME).read_text(encoding="utf-8").splitlines():
        digest, _, name = line.partition("  ")
        listed[name] = digest
    present = {p.name: p for p in _files(folder)}
    problems = [f"fehlt: {n}" for n in sorted(listed) if n not in present]
    problems += [f"nicht gelistet: {n}" for n in sorted(present) if n not in listed]
    problems += [f"geändert: {n}" for n in sorted(listed) if n in present and _digest(present[n]) != listed[n]]
    return problems


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--write", type=Path, metavar="ORDNER")
    mode.add_argument("--verify", type=Path, metavar="ORDNER")
    args = parser.parse_args(argv)
    if args.write:
        target = write(args.write)
        print(f"{target} geschrieben: {len(target.read_text(encoding='utf-8').splitlines())} Dateien")
        return 0
    problems = verify(args.verify)
    for p in problems:
        print(f"SHA256SUMS FEHLER {p}", file=sys.stderr)
    if problems:
        return 1
    print(f"SHA256SUMS OK {len(_files(args.verify))}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
