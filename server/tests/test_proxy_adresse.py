"""Nr. 109: Eine Proxy-Adresse, die die App ablehnt, nimmt das Portal nicht an. Sonst lehnt jedes Gerät die ganze Konfiguration
ab, auch neue Sperren. Die Tabelle prüft auch die App (ProxyAddressPortalTest in WhisperLoom.Core.Tests)."""

import json
import logging
from pathlib import Path

import pytest
from fastapi.testclient import TestClient

from whisperloom_server import dateimodus, db, katalog, log, richtlinie
from whisperloom_server.app import create_app

from .conftest import BASIS, admin_client, bearer, enroll, neue_einst, neue_firma, seiten_csrf, sql

TABELLE = json.loads((Path(__file__).resolve().parents[2] / "tests/fixtures/proxy-addresses.json").read_text(encoding="utf-8"))
FALSCH = "http://nutzer:1234/geheim@proxy.example:3128"


@pytest.mark.parametrize("zeile", TABELLE, ids=lambda z: z["address"] or "leer")
def test_portal_nimmt_nur_adressen_die_die_app_annimmt(zeile):
    e = katalog.eintrag("desktop.proxyUrl")
    assert zeile["app"] or not zeile["portal"]
    if zeile["portal"]:
        assert katalog.wert_pruefen(e, zeile["address"]) == zeile["address"]
    else:
        with pytest.raises(katalog.Ungueltig):
            katalog.wert_pruefen(e, zeile["address"])


@pytest.mark.parametrize("sprache,hinweis", [("de", "Diese Adresse geht nicht"),
                                             ("en", "This address does not work")])
@pytest.mark.parametrize("stufe", ["fixed", "default"])
def test_formular_lehnt_ab_und_behaelt_den_alten_stand(app, einst, uhr, sprache, hinweis, stufe):
    f = neue_firma(einst, "firma-a")
    admin = admin_client(app, einst, uhr, f["id"], "anna")
    admin.cookies.set("wl_sprache", sprache)

    def speichern(adresse):
        return admin.post("/richtlinie", data={"csrf": seiten_csrf(admin, "/richtlinie"), "s:desktop.proxyUrl": stufe,
                                               "w:desktop.proxyUrl": adresse}, follow_redirects=False)

    assert speichern("http://proxy.example:3128").status_code == 303
    r = speichern(FALSCH)
    assert r.status_code == 400 and hinweis in r.text
    werte = [tuple(z) for z in sql(einst, "SELECT stufe, wert FROM richtlinie WHERE pfad = 'desktop.proxyUrl'")]
    assert werte == [(stufe, '"http://proxy.example:3128"')]


# --- Schon gespeicherte Adressen: Ältere Server nahmen sie an. Der Server startet, nennt das Feld und verteilt sie nicht. ---
GUT = "http://proxy.example:3128"
ANDERE = "http://gruppe.example:3128"
MODUS, ADRESSE = "desktop.proxyMode", "desktop.proxyUrl"


@pytest.fixture
def protokoll():
    """log.propagate ist aus, caplog sieht deshalb nichts. Zuerst einrichten: Mit fremdem Handler bliebe der Level aus."""
    log.einrichten()
    zeilen = []
    fang = logging.Handler()
    fang.emit = lambda r: zeilen.append(r.getMessage())
    log.log.addHandler(fang)
    yield zeilen
    log.log.removeHandler(fang)


def _zeile(einst, fid, gid, pfad, stufe, wert):
    """An der Prüfung vorbei, wie von einem älteren Server gespeichert."""
    con = db.verbinden(einst.db_pfad)
    try:
        con.execute("INSERT INTO richtlinie (firma_id, gruppe_id, pfad, stufe, wert) VALUES (?, ?, ?, ?, ?)",
                    (fid, gid, pfad, stufe, json.dumps(wert)))
    finally:
        con.close()


def _gruppe(einst, fid, gid="g_v", name="Vertrieb"):
    con = db.verbinden(einst.db_pfad)
    try:
        con.execute("INSERT INTO gruppe (id, firma_id, name, angelegt_ms) VALUES (?, ?, ?, 0)", (gid, fid, name))
    finally:
        con.close()


def _wirksam(einst, fid, gid=None):
    con = db.verbinden(einst.db_pfad)
    try:
        return richtlinie.aufloesen(con, fid, gid)
    finally:
        con.close()


def _datei(pfad, policy, gruppen=(), **felder):
    pfad.write_text(json.dumps({"tenants": [{"slug": "firma-a", "name": "A", "code": "ABCD-EFGH-JKMN-PQRS", "autoApprove": True,
                                             "policy": policy, "groups": list(gruppen), **felder}]}), encoding="utf-8")


def test_datei_mit_unbrauchbarer_adresse_startet_ohne_proxy_vorgabe(tmp_path, uhr, protokoll):
    datei = tmp_path / "firmen.json"
    _datei(datei, {MODUS: {"level": "fixed", "value": "manual"}, ADRESSE: {"level": "fixed", "value": FALSCH},
                   "refine.stage": {"level": "fixed", "value": "polish"}})
    einst = neue_einst(tmp_path, uhr, anmeldearten=("file",), konfig_datei=datei)
    with TestClient(create_app(einst), base_url=BASIS) as c:
        k = c.get("/api/v1/config", headers=bearer(enroll(c, "ABCD-EFGH-JKMN-PQRS")["deviceToken"])).json()
    assert k["settings"]["refine"]["stage"] == "polish" and k["policy"]["levels"]["refine.stage"] == "fixed"
    assert "desktop" not in k["settings"] and not {MODUS, ADRESSE} & set(k["policy"]["levels"])
    assert "adresse unbrauchbar, nicht verteilt firma=firma-a feld=desktop.proxyUrl" in protokoll
    assert not any("geheim" in z or "nutzer" in z for z in protokoll)
    # Das Passwort in der Adresse landet auch nicht in der Datenbank.
    assert not any(b"geheim" in d.read_bytes() for d in einst.daten.glob("whisperloom-server.db*"))


def test_datei_neu_laden_setzt_sperren_trotz_unbrauchbarer_adresse(tmp_path, uhr, protokoll):
    datei = tmp_path / "firmen.json"
    policy = {ADRESSE: {"level": "fixed", "value": FALSCH}}
    _datei(datei, policy)
    einst = neue_einst(tmp_path, uhr, anmeldearten=("file",), konfig_datei=datei)
    beobachter = create_app(einst).state.datei
    gruppe = {"name": "Vertrieb", "policy": {ADRESSE: {"level": "default", "value": FALSCH}}}
    _datei(datei, {**policy, "history.enabled": {"level": "fixed", "value": False}}, [gruppe])
    protokoll.clear()
    assert beobachter.laden() is True
    fid = sql(einst, "SELECT id FROM firma")[0][0]
    assert _wirksam(einst, fid) == {"history.enabled": ("fixed", False)}
    assert "adresse unbrauchbar, nicht verteilt firma=firma-a gruppe=Vertrieb feld=desktop.proxyUrl" in protokoll
    _datei(datei, {ADRESSE: {"level": "fixed", "value": GUT}})
    protokoll.clear()
    assert beobachter.laden() is True
    assert _wirksam(einst, fid) == {ADRESSE: ("fixed", GUT)} and not any("unbrauchbar" in z for z in protokoll)


@pytest.mark.parametrize("eintrag", [{"level": "gesperrt", "value": FALSCH}, {"level": "fixed", "value": 3128},
                                     {"level": "fixed", "value": "http://" + "a" * 300}])
def test_datei_andere_fehler_am_selben_feld_halten_den_start_auf(tmp_path, uhr, eintrag):
    datei = tmp_path / "firmen.json"
    _datei(datei, {ADRESSE: eintrag})
    with pytest.raises(dateimodus.DateiFehler) as fehler:
        create_app(neue_einst(tmp_path, uhr, anmeldearten=("file",), konfig_datei=datei))
    assert "policy.desktop.proxyUrl" in str(fehler.value) and "geheim" not in str(fehler.value)


def test_alte_adresse_aus_dem_portal_wird_nicht_verteilt_und_gemeldet(einst, protokoll):
    f = neue_firma(einst, "firma-a", auto_freigabe=1)
    zu = neue_firma(einst, "firma-zu", gesperrt=1)
    for fid in (f["id"], zu["id"]):
        _zeile(einst, fid, "", MODUS, "fixed", "manual")
        _zeile(einst, fid, "", ADRESSE, "fixed", FALSCH)
    _zeile(einst, f["id"], "", "history.enabled", "fixed", False)
    with TestClient(create_app(einst), base_url=BASIS) as c:
        kopf = bearer(enroll(c, f["code"])["deviceToken"])
        r = c.get("/api/v1/config", headers=kopf)
        assert r.json()["policy"]["historyEnabled"] is False and "desktop" not in r.json()["settings"]
        assert not {MODUS, ADRESSE} & set(r.json()["policy"]["levels"])
        etag = {"If-None-Match": r.headers["ETag"]}
        assert c.get("/api/v1/config", headers={**kopf, **etag}).status_code == 304
        sql(einst, "UPDATE richtlinie SET wert = ? WHERE pfad = ? AND firma_id = ?", (json.dumps(GUT), ADRESSE, f["id"]))
        neu = c.get("/api/v1/config", headers={**kopf, **etag})
        assert neu.status_code == 200 and neu.json()["settings"]["desktop"] == {"proxyMode": "manual", "proxyUrl": GUT}
    assert [z for z in protokoll if "unbrauchbar" in z] == [
        "adresse unbrauchbar, nicht verteilt firma=firma-a feld=desktop.proxyUrl"]


FEST_MANUELL = ("fixed", "manual")


@pytest.mark.parametrize("firma,gruppe,erwartet", [
    # Die Adresse der Gruppe geht nicht: Es gilt die der Firma.
    ({MODUS: FEST_MANUELL, ADRESSE: ("fixed", GUT)}, {ADRESSE: ("fixed", FALSCH)},
     {MODUS: FEST_MANUELL, ADRESSE: ("fixed", GUT)}),
    # Die der Firma geht nicht, die der Gruppe schon.
    ({MODUS: FEST_MANUELL, ADRESSE: ("fixed", FALSCH)}, {ADRESSE: ("default", ANDERE)},
     {MODUS: FEST_MANUELL, ADRESSE: ("default", ANDERE)}),
    # Die Gruppe gibt die Adresse frei: Dort trägt der Nutzer sie ein, „manuell“ bleibt.
    ({MODUS: FEST_MANUELL, ADRESSE: ("fixed", FALSCH)}, {ADRESSE: ("free", None)}, {MODUS: FEST_MANUELL}),
    ({MODUS: FEST_MANUELL}, {}, {MODUS: FEST_MANUELL}),
    # Beide gehen nicht.
    ({MODUS: FEST_MANUELL, ADRESSE: ("fixed", FALSCH)}, {ADRESSE: ("fixed", FALSCH)}, {}),
    # Das „manuell“ der Gruppe fällt mit ihrer Adresse weg, der Modus der Firma gilt wieder.
    ({MODUS: ("fixed", "system")}, {MODUS: FEST_MANUELL, ADRESSE: ("fixed", FALSCH)}, {MODUS: ("fixed", "system")}),
    # Eine leere Adresse der Firma ist auch keine.
    ({MODUS: FEST_MANUELL, ADRESSE: ("fixed", "")}, {ADRESSE: ("fixed", FALSCH)}, {ADRESSE: ("fixed", "")}),
    # Andere Modi brauchen keine Adresse.
    ({MODUS: ("fixed", "off"), ADRESSE: ("fixed", FALSCH)}, {}, {MODUS: ("fixed", "off")}),
    ({ADRESSE: ("fixed", "")}, {}, {ADRESSE: ("fixed", "")}),
])
def test_firma_und_gruppe(einst, firma, gruppe, erwartet):
    fid = neue_firma(einst, "firma-a")["id"]
    _gruppe(einst, fid)
    for gid, ebene in (("", firma), ("g_v", gruppe)):
        for pfad, (stufe, wert) in ebene.items():
            _zeile(einst, fid, gid, pfad, stufe, wert)
    assert _wirksam(einst, fid, "g_v") == erwartet


@pytest.mark.parametrize("sprache,hinweis", [("de", "Diese Adresse nimmt der Server nicht an"),
                                             ("en", "The server does not accept this address")])
def test_portal_zeigt_den_hinweis_am_feld(app, einst, uhr, sprache, hinweis):
    fid = neue_firma(einst, "firma-a")["id"]
    _gruppe(einst, fid)
    _gruppe(einst, fid, "g_e", "Eigene")
    admin = admin_client(app, einst, uhr, fid, "anna")
    admin.cookies.set("wl_sprache", sprache)
    assert hinweis not in admin.get("/richtlinie").text
    _zeile(einst, fid, "", ADRESSE, "fixed", FALSCH)
    _zeile(einst, fid, "g_e", ADRESSE, "fixed", GUT)
    seite = admin.get("/richtlinie").text
    assert seite.count(hinweis) == 1 and "Nichts gespeichert" not in seite and "Nothing saved" not in seite
    assert admin.get("/richtlinie?gruppe=g_v").text.count(hinweis) == 1  # erbt die Adresse der Firma
    assert hinweis not in admin.get("/richtlinie?gruppe=g_e").text
    # Das Formular nimmt sie weiter nicht an.
    r = admin.post("/richtlinie", data={"csrf": seiten_csrf(admin, "/richtlinie"), "s:" + ADRESSE: "fixed",
                                        "w:" + ADRESSE: FALSCH})
    assert r.status_code == 400 and hinweis not in r.text
