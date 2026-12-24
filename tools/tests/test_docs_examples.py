"""Beispiele und Bezeichnungen in docs/ passen zur App: Sperren je Pfad, heutige Knöpfe, alle Modusnamen."""
from __future__ import annotations

import json
import re
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
DOCS = ROOT / "docs"


def text(path: Path) -> str:
    return path.read_text(encoding="utf-8")


class DocsExamplesTest(unittest.TestCase):
    def test_server_examples_lock_single_paths(self):
        """Eine Stufe auf einen ganzen Abschnitt sperrt auch Felder, die die App vom Server gar nicht übernimmt."""
        blocks = [json.loads(b) for b in re.findall(r"```json\n(.*?)```", text(DOCS / "server-api.md").replace("\r\n", "\n"), re.S)
                  if '"levels"' in b]
        self.assertGreaterEqual(len(blocks), 2)
        for block in blocks:
            for path in block["policy"]["levels"]:
                self.assertIn(".", path, "Abschnitt statt Einzelpfad")
                section, field = path.split(".", 1)
                self.assertIn(field, block["settings"][section], "Stufe ohne Wert im Beispiel")

    def test_overview_of_local_models_names_existing_labels(self):
        doc = text(DOCS / "local-models.md")
        for language, quotes, count in (("de", r"„([^“]+)“", 5), ("en", r"“([^”]+)”", 5)):
            catalog = set(json.loads(text(ROOT / "src/WhisperLoom.App/Localization" / f"{language}.json")).values())
            table = doc.split("## English")[0 if language == "de" else 1].split("\n### ")[1]
            rows = [line.split("|")[3] for line in table.splitlines() if line.startswith("|")][2:]
            labels = [label for row in rows for label in re.findall(quotes, row)]
            self.assertGreaterEqual(len(labels), count, table)
            for label in labels:
                self.assertIn(label, catalog, f"{language}: kein Text der Oberfläche")

    def test_local_models_name_the_buttons_of_today(self):
        german, english = text(DOCS / "local-models.md").split("## English")
        for language, part in (("de", german), ("en", english)):
            catalog = json.loads(text(ROOT / "src/WhisperLoom.App/Localization" / f"{language}.json"))
            for key in ("Models_Load", "Key_Check"):
                self.assertIn(catalog[key], part, key)

    def test_linux_shortcuts_name_every_mode(self):
        """Alle Modi, die „stage“ annimmt; „readable“ gibt es nur noch als alten gespeicherten Wert, die App lehnt es ab."""
        keys = re.findall(r'RefineMode\.\w+ => "(\w+)"', text(ROOT / "src/WhisperLoom.Core/Contracts/RefineMode.cs"))
        self.assertIn("instruct", keys)
        keys.remove("readable")
        german, english = text(DOCS / "linux-shortcuts.md").split("(English)", 1)
        row = next(line for line in german.splitlines() if line.startswith("| `stage prompt`"))
        listed = re.search(r"stage <([^>]+)>", english).group(1).split("|")
        for key in keys:
            self.assertIn(f"`{key}`", row)
            self.assertIn(key, listed)
        self.assertNotIn("readable", row + english)


if __name__ == "__main__":
    unittest.main()
