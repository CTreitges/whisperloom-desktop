"""Tests für build/checksums.py: SHA256SUMS schreiben und prüfen, Release-Workflow (Lieferkette, Kompass 01a1ca1a-9607).

Aufruf: python -m unittest discover -s build/tests
"""
from __future__ import annotations

import contextlib
import hashlib
import io
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent))
import checksums  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent.parent


def _release(tmp: str) -> Path:
    d = Path(tmp) / "Releases"
    d.mkdir()
    (d / "WhisperLoom-win-Setup.exe").write_bytes(b"setup")
    (d / "releases.win.json").write_text('{"Assets":[]}', encoding="utf-8")
    (d / "WhisperLoom-1.2.3-full.nupkg").write_bytes(b"\x00\x01nupkg")
    return d


class ChecksumsTest(unittest.TestCase):
    def test_schreibt_shasum_format_sortiert_ohne_sich_selbst(self):
        with tempfile.TemporaryDirectory() as tmp:
            d = _release(tmp)
            path = checksums.write(d)
            self.assertEqual(path.name, "SHA256SUMS")
            lines = path.read_text(encoding="utf-8").splitlines()
            names = [line.split("  ", 1)[1] for line in lines]
            self.assertEqual(names, sorted(["WhisperLoom-win-Setup.exe", "releases.win.json", "WhisperLoom-1.2.3-full.nupkg"]))
            self.assertIn(f"{hashlib.sha256(b'setup').hexdigest()}  WhisperLoom-win-Setup.exe", lines)
            self.assertNotIn(b"\r", path.read_bytes())  # sha256sum -c unter Linux liest nur LF
            # Zweiter Lauf nimmt die eigene Datei nicht auf.
            checksums.write(d)
            self.assertNotIn("SHA256SUMS", path.read_text(encoding="utf-8"))

    def test_punktdateien_werden_nicht_gelistet(self):
        with tempfile.TemporaryDirectory() as tmp:
            d = _release(tmp)
            (d / ".DS_Store").write_bytes(b"x")
            self.assertNotIn(".DS_Store", checksums.write(d).read_text(encoding="utf-8"))
            self.assertEqual(checksums.verify(d), [])

    def test_pruefung_ok(self):
        with tempfile.TemporaryDirectory() as tmp:
            d = _release(tmp)
            checksums.write(d)
            self.assertEqual(checksums.verify(d), [])

    def test_pruefung_findet_veraenderte_fehlende_und_nicht_gelistete_dateien(self):
        with tempfile.TemporaryDirectory() as tmp:
            d = _release(tmp)
            checksums.write(d)
            (d / "WhisperLoom-win-Setup.exe").write_bytes(b"manipuliert")
            (d / "releases.win.json").unlink()
            (d / "untergeschoben.exe").write_bytes(b"x")
            problems = checksums.verify(d)
            self.assertIn("geändert: WhisperLoom-win-Setup.exe", problems)
            self.assertIn("fehlt: releases.win.json", problems)
            self.assertIn("nicht gelistet: untergeschoben.exe", problems)

    def test_leerer_ordner_ist_ein_fehler(self):
        with tempfile.TemporaryDirectory() as tmp:
            d = Path(tmp) / "leer"
            d.mkdir()
            with self.assertRaises(ValueError):
                checksums.write(d)

    def test_unterordner_sind_ein_fehler(self):
        # gh release create lädt nur Dateien hoch; ein Unterordner hieße, der Download hat die Struktur verändert.
        with tempfile.TemporaryDirectory() as tmp:
            d = _release(tmp)
            (d / "sub").mkdir()
            with self.assertRaises(ValueError):
                checksums.write(d)

    def test_cli_exit_codes(self):
        with tempfile.TemporaryDirectory() as tmp:
            d = _release(tmp)
            with contextlib.redirect_stdout(io.StringIO()) as out:
                self.assertEqual(checksums.main(["--write", str(d)]), 0)
                self.assertEqual(checksums.main(["--verify", str(d)]), 0)
            self.assertIn("SHA256SUMS OK 3", out.getvalue())
            (d / "WhisperLoom-win-Setup.exe").write_bytes(b"anders")
            with contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(io.StringIO()) as err:
                self.assertEqual(checksums.main(["--verify", str(d)]), 1)
            self.assertIn("geändert: WhisperLoom-win-Setup.exe", err.getvalue())


class ReleaseWorkflowTest(unittest.TestCase):
    """Lieferkette im Release-Workflow: Prüfsummen auch im Probelauf, Herkunftsnachweis nur im echten Release."""

    def setUp(self):
        self.workflow = (ROOT / ".github" / "workflows" / "release.yml").read_text(encoding="utf-8")

    def _job(self, name: str) -> str:
        start = self.workflow.index(f"\n  {name}:\n")
        rest = self.workflow[start + 1:]
        nxt = [i for i in (rest.find("\n  " + j + ":\n") for j in ("meta", "test", "pack", "checksums", "release")) if i > 0]
        return rest[:min(nxt)] if nxt else rest

    def test_checksums_job_laeuft_auch_im_probelauf(self):
        job = self._job("checksums")
        self.assertNotIn("dry_run", job)  # kein if: läuft immer nach pack
        self.assertIn("python build/checksums.py --write Releases", job)
        self.assertIn("python build/checksums.py --verify Releases", job)
        self.assertIn("name: sha256sums", job)

    def test_release_attestiert_genau_die_gelisteten_dateien(self):
        job = self._job("release")
        self.assertIn("needs: [meta, pack, checksums]", job)
        self.assertIn("actions/attest@1e69f48acb82d1966a394da916b4c1698aa569d6", job)  # v4.2.2, per SHA gepinnt
        self.assertIn("subject-checksums: Releases/SHA256SUMS", job)
        for perm in ("contents: write", "id-token: write", "attestations: write"):
            self.assertIn(perm, job)
        self.assertNotIn("artifact-metadata: write", job)  # nur für OCI-Images (push-to-registry)
        # Vor dem Attestieren noch einmal gegen die Dateien prüfen, Attestation vor dem Hochladen.
        self.assertLess(job.index("sha256sum -c SHA256SUMS"), job.index("actions/attest@"))
        self.assertLess(job.index("actions/attest@"), job.index("gh release create"))

    def test_oidc_nur_im_release_job(self):
        self.assertEqual(self.workflow.count("id-token: write"), 1)
        self.assertIn("permissions:\n  contents: read", self.workflow)


if __name__ == "__main__":
    unittest.main()
