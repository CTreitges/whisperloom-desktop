"""Richtlinie mit drei Stufen je Pfad (Fest/Vorgabe/Frei) und Auflösung Firma → Gruppe.

Gespeichert je (firma_id, gruppe_id, pfad): Firma = gruppe_id ''. Auf Firmenebene heißt „Frei“: keine Zeile.
Eine Gruppe überschreibt die Firma je Pfad, auch mit „Frei“ (Zeile mit stufe 'free'); ohne Zeile erbt sie.
Ausgabe für die Client-API nach docs/server-api.md §3.3 (`settings` + `policy.levels`).
"""

import json
import sqlite3

from .katalog import PROXY_ADRESSE, PROXY_MODUS, Ungueltig, eintrag, gespeicherte_adresse_ok, stufen_fuer, wert_pruefen
from .log import ereignis

STUFEN = ("fixed", "default", "free")


def setzen(con: sqlite3.Connection, firma_id: str, gruppe_id: str, pfad: str, stufe: str, roh) -> None:
    e = eintrag(pfad)
    if stufe not in STUFEN:
        raise Ungueltig("h.wert")
    if stufe == "fixed" and e.kuerzel:
        raise Ungueltig("h.kuerzel_fest")
    if stufe not in stufen_fuer(e):
        raise Ungueltig("h.wert")
    if stufe == "free" and not gruppe_id:
        loeschen(con, firma_id, gruppe_id, pfad)
        return
    _schreiben(con, firma_id, gruppe_id, pfad, stufe, None if stufe == "free" else wert_pruefen(e, roh))


def _schreiben(con: sqlite3.Connection, firma_id: str, gruppe_id: str, pfad: str, stufe: str, wert) -> None:
    con.execute(
        "INSERT INTO richtlinie (firma_id, gruppe_id, pfad, stufe, wert) VALUES (?, ?, ?, ?, ?) "
        "ON CONFLICT (firma_id, gruppe_id, pfad) DO UPDATE SET stufe = excluded.stufe, wert = excluded.wert",
        (firma_id, gruppe_id, pfad, stufe, json.dumps(wert)),
    )


def adresse_verwerfen(con: sqlite3.Connection, firma_id: str, gruppe_id: str, stufe: str) -> None:
    """Datei-Modus: Hier steht eine Proxy-Adresse, die der Server nicht annimmt. Gespeichert wird nur das, nicht die Adresse
    (sie kann ein Passwort enthalten); [aufloesen] und [unbrauchbare_melden] behandeln sie wie einen alten Wert."""
    _schreiben(con, firma_id, gruppe_id, PROXY_ADRESSE, stufe, None)


def loeschen(con: sqlite3.Connection, firma_id: str, gruppe_id: str, pfad: str) -> None:
    con.execute("DELETE FROM richtlinie WHERE firma_id = ? AND gruppe_id = ? AND pfad = ?", (firma_id, gruppe_id, pfad))


def eintraege(con: sqlite3.Connection, firma_id: str, gruppe_id: str = "") -> dict[str, tuple[str, object]]:
    rows = con.execute(
        "SELECT pfad, stufe, wert FROM richtlinie WHERE firma_id = ? AND gruppe_id = ?", (firma_id, gruppe_id)
    ).fetchall()
    return {r["pfad"]: (r["stufe"], json.loads(r["wert"])) for r in rows}


def adresse_unbrauchbar(ebene: dict[str, tuple[str, object]]) -> bool:
    stufe, wert = ebene.get(PROXY_ADRESSE, ("free", None))
    return stufe != "free" and not gespeicherte_adresse_ok(wert)


def aufloesen(con: sqlite3.Connection, firma_id: str, gruppe_id: str | None) -> dict[str, tuple[str, object]]:
    """Wirksame Stufen für ein Gerät: Firma, darüber die Gruppe; „Frei“ fällt heraus.

    Eine unbrauchbare Proxy-Adresse fällt je Ebene weg, bevor die Gruppe die Firma überschreibt: Mit ihr lehnte jedes
    Gerät die ganze Konfiguration ab, auch neue Sperren. Bleibt dadurch keine Adresse übrig, gilt auch „manuell“ nicht.
    „Manuell“ ohne je gesetzte Adresse bleibt: Dann trägt der Nutzer sie selbst ein."""
    ebenen = [eintraege(con, firma_id), eintraege(con, firma_id, gruppe_id) if gruppe_id else {}]
    kaputt = [ebene for ebene in ebenen if adresse_unbrauchbar(ebene)]
    for ebene in kaputt:
        del ebene[PROXY_ADRESSE]
    stufe, uebrig = {**ebenen[0], **ebenen[1]}.get(PROXY_ADRESSE, ("", ""))
    if kaputt and stufe != "free" and not uebrig:
        for ebene in ebenen:
            if ebene.get(PROXY_MODUS, ("", None))[1] == "manual":
                del ebene[PROXY_MODUS]
    return {p: sw for p, sw in {**ebenen[0], **ebenen[1]}.items() if sw[0] != "free"}


def unbrauchbare_melden(con: sqlite3.Connection) -> None:
    """Je Firma bzw. Gruppe mit einer Proxy-Adresse, die [aufloesen] weglässt, eine Log-Zeile mit dem Feld, nie mit dem Wert."""
    rows = con.execute(
        "SELECT f.slug, g.name AS gruppe, r.wert FROM richtlinie r JOIN firma f ON f.id = r.firma_id "
        "LEFT JOIN gruppe g ON g.id = r.gruppe_id WHERE r.pfad = ? AND r.stufe != 'free' AND f.gesperrt = 0 "
        "AND (r.gruppe_id = '' OR g.id IS NOT NULL) ORDER BY f.slug, g.name", (PROXY_ADRESSE,)
    ).fetchall()
    for r in rows:
        if not gespeicherte_adresse_ok(json.loads(r["wert"])):
            gruppe = {"gruppe": r["gruppe"]} if r["gruppe"] else {}
            ereignis("adresse unbrauchbar, nicht verteilt", firma=r["slug"], **gruppe, feld=PROXY_ADRESSE)


def _einsetzen(ziel: dict, pfad: str, wert) -> None:
    *abschnitte, blatt = pfad.split(".")
    for a in abschnitte:
        ziel = ziel.setdefault(a, {})
    ziel[blatt] = wert


def als_konfig(wirksam: dict[str, tuple[str, object]]) -> tuple[dict, dict]:
    """(settings, policy) nach docs/server-api.md §3.3."""
    settings: dict = {"schemaVersion": 1}
    levels: dict[str, str] = {}
    policy: dict = {}
    for pfad in sorted(wirksam):
        stufe, wert = wirksam[pfad]
        if pfad.startswith("policy."):
            if stufe == "fixed":
                policy[pfad.removeprefix("policy.")] = wert
            continue
        if stufe == "fixed" and eintrag(pfad).kuerzel:
            stufe = "default"  # Altbestand absichern: Tastenkürzel sind nie Fest
        _einsetzen(settings, pfad, wert)
        levels[pfad] = stufe
    if wirksam.get("history.enabled", ("", None))[0] == "fixed":
        policy["historyEnabled"] = wirksam["history.enabled"][1]
    return settings, {"levels": levels, **policy}
