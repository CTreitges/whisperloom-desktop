"""Nr. 109: Eine Proxy-Adresse, die die App ablehnt, nimmt das Portal nicht an. Sonst lehnt jedes Gerät die ganze Konfiguration
ab, auch neue Sperren. Die Tabelle prüft auch die App (ProxyAddressPortalTest in WhisperLoom.Core.Tests)."""

import json
from pathlib import Path

import pytest

from whisperloom_server import dateimodus, katalog

from .conftest import admin_client, neue_einst, neue_firma, seiten_csrf, sql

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


@pytest.mark.parametrize("sprache,hinweis", [("de", "Mit dieser Adresse kann die App nichts anfangen"),
                                             ("en", "The app cannot use this address")])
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


def test_datei_nennt_das_feld_ohne_den_wert(tmp_path, uhr):
    datei = tmp_path / "firmen.json"
    datei.write_text(json.dumps({"tenants": [{"slug": "firma-a", "name": "A", "policy": {
        "desktop.proxyUrl": {"level": "fixed", "value": FALSCH}}}]}), encoding="utf-8")
    from whisperloom_server.app import create_app

    with pytest.raises(dateimodus.DateiFehler) as fehler:
        create_app(neue_einst(tmp_path, uhr, anmeldearten=("file",), konfig_datei=datei))
    assert "policy.desktop.proxyUrl" in str(fehler.value) and "geheim" not in str(fehler.value)
