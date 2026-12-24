"""Audit F9 (sec-wl-desktop): Hinter einem Reverse-Proxy ohne WL_TRUSTED_PROXIES zählt nur die Gegenstelle.

Dann teilen sich alle Besucher eine Adresse: Wenige Fehlversuche eines Dritten sperren alle aus (die Sperre je
Benutzer und IP aus Review M-5 greift nicht mehr), und die Rate-Limits je IP gelten für alle gemeinsam.
Abhilfe: Compose-Beispiel mit festem Netz und WL_CLIENT_IP_PROXIES, Warnung beim Start an
Nicht-Loopback und an Loopback mit nicht lokaler WL_BASE_URL.
WL_CLIENT_IP_PROXIES gilt nur für X-Forwarded-For: Das Beispiel darf die Startsperre für trusted_header nicht aushebeln.
"""

import ipaddress
from pathlib import Path
from types import SimpleNamespace

import pytest
from fastapi import Request
from fastapi.testclient import TestClient

from whisperloom_server import cli, netz
from whisperloom_server.app import create_app
from whisperloom_server.config import Einstellungen, KonfigFehler, netze_lesen

from .conftest import BASIS, PASSWORT, neue_einst, neue_firma, neuer_admin, passwort_login

FALSCH = "falsch-falsch-falsch"
GATEWAY = "172.30.0.1"  # Gegenstelle im Container, wenn Caddy/nginx auf dem Host an 127.0.0.1:8080 weiterleitet
COMPOSE = Path(__file__).resolve().parents[1] / "docker-compose.yml"


def _hinter_proxy(app, client_ip: str) -> TestClient:
    return TestClient(app, base_url=BASIS, client=(GATEWAY, 1), headers={"X-Forwarded-For": client_ip})


def _angriff_dann_echter_admin(einst) -> int:
    app = create_app(einst)
    f = neue_firma(einst, "muster")
    neuer_admin(einst, f["id"], "chef")
    angreifer = _hinter_proxy(app, "203.0.113.7")
    for _ in range(5):
        assert passwort_login(angreifer, "chef", FALSCH).status_code == 200
    return passwort_login(_hinter_proxy(app, "198.51.100.20"), "chef", PASSWORT).status_code


def test_beleg_ohne_vertraute_proxys_sperrt_ein_fremder_alle_aus(tmp_path, uhr):
    """Beleg F9: gleiche Gegenstelle, verschiedene X-Forwarded-For – der echte Admin ist mit ausgesperrt."""
    assert _angriff_dann_echter_admin(neue_einst(tmp_path, uhr)) == 429


def test_mit_vertrautem_proxy_bleibt_die_sperre_beim_angreifer(tmp_path, uhr):
    einst = neue_einst(tmp_path, uhr, vertraute_proxies=netze_lesen(f"{GATEWAY}/32"))
    assert _angriff_dann_echter_admin(einst) == 303


def test_mit_client_ip_proxy_bleibt_die_sperre_beim_angreifer(tmp_path, uhr):
    einst = neue_einst(tmp_path, uhr, client_ip_proxies=netze_lesen(f"{GATEWAY}/32"))
    assert _angriff_dann_echter_admin(einst) == 303


def test_client_ip_proxy_darf_den_anmelde_header_nicht_setzen(tmp_path, uhr):
    """Review-Fund: Über das Gateway kommt jeder Besucher; sein Remote-User darf nie als Anmeldung gelten."""
    einst = neue_einst(tmp_path, uhr, anmeldearten=("trusted_header",), vertraute_proxies=netze_lesen("172.30.0.10/32"),
                       client_ip_proxies=netze_lesen(f"{GATEWAY}/32"))
    app = create_app(einst)
    neuer_admin(einst, neue_firma(einst, "muster")["id"], "chef", mit_totp=False)
    kopf = {"Remote-User": "chef"}
    vom_gateway = TestClient(app, base_url=BASIS, client=(GATEWAY, 1))
    assert vom_gateway.get("/", headers=kopf, follow_redirects=False).status_code == 403
    vom_proxy = TestClient(app, base_url=BASIS, client=("172.30.0.10", 1))
    assert vom_proxy.get("/", headers=kopf, follow_redirects=False).status_code == 200


@pytest.mark.parametrize("felder", [{"client_ip_proxies": "172.30.0.10/32"}, {"vertraute_proxies": "172.30.0.10/32"}])
def test_proxy_container_ohne_gateway_freigabe_laesst_die_adresse_nicht_waehlen(felder):
    """Review-Fund: Besucher kommt am Proxy-Container als Gateway an und schickt selbst ein X-Forwarded-For mit."""
    einst = Einstellungen(daten=Path("x"), **{k: netze_lesen(v) for k, v in felder.items()})
    anfrage = Request({"type": "http", "client": ("172.30.0.10", 1), "headers": [(b"x-forwarded-for", b"6.6.6.6, 172.30.0.1")],
                       "app": SimpleNamespace(state=SimpleNamespace(einst=einst))})
    assert netz.client_ip(anfrage) == GATEWAY


def test_local_only_gilt_nicht_ueber_einen_client_ip_proxy(tmp_path, uhr):
    einst = neue_einst(tmp_path, uhr, anmeldearten=("local_only",), basis_url="http://127.0.0.1:8080",
                       client_ip_proxies=netze_lesen("127.0.0.1/32"))
    c = TestClient(create_app(einst), base_url="http://127.0.0.1:8080", client=("127.0.0.1", 1))
    assert c.get("/", follow_redirects=False).status_code == 403


def test_compose_beispiel_mit_trusted_header_startet_nicht_ohne_bewusste_freigabe(monkeypatch, tmp_path):
    """Review-Fund: Nur WL_AUTH_MODES im Beispiel umzustellen, muss wie vorher am Start scheitern."""
    yaml = pytest.importorskip("yaml")
    umgebung = yaml.safe_load(COMPOSE.read_text(encoding="utf-8"))["services"]["whisperloom-server"]["environment"]
    for name in ("WL_TRUSTED_PROXIES", "WL_CLIENT_IP_PROXIES", "WL_CONFIG_FILE", "WL_UPSTREAM_ALLOW"):
        monkeypatch.delenv(name, raising=False)
    for name, wert in {**umgebung, "WL_DATA_DIR": str(tmp_path)}.items():
        monkeypatch.setenv(name, wert)
    assert Einstellungen.aus_umgebung().client_ip_proxies == netze_lesen(f"{GATEWAY}/32")
    monkeypatch.setenv("WL_AUTH_MODES", "trusted_header")
    with pytest.raises(KonfigFehler, match="WL_TRUSTED_PROXIES"):
        Einstellungen.aus_umgebung()


def test_fehler_nennt_die_richtige_variable():
    with pytest.raises(KonfigFehler, match="^WL_CLIENT_IP_PROXIES: "):
        netze_lesen("kein-netz", "WL_CLIENT_IP_PROXIES")


def test_compose_beispiel_setzt_festes_netz_und_client_ip_proxy():
    yaml = pytest.importorskip("yaml")
    compose = yaml.safe_load(COMPOSE.read_text(encoding="utf-8"))
    dienst = compose["services"]["whisperloom-server"]
    assert "WL_TRUSTED_PROXIES" not in dienst["environment"]
    proxys = netze_lesen(dienst["environment"]["WL_CLIENT_IP_PROXIES"])
    assert proxys and all(n.prefixlen == n.max_prefixlen for n in proxys)  # genaue Adressen, nie ein ganzes Netz
    (netzname,) = dienst["networks"]
    ipam = compose["networks"][netzname]["ipam"]["config"][0]
    subnetz = ipaddress.ip_network(ipam["subnet"])
    assert ipaddress.ip_address(ipam["gateway"]) == proxys[0].network_address
    assert all(n.subnet_of(subnetz) for n in proxys)


def test_ci_override_gibt_nur_den_fake_anbieter_im_festen_netz_frei():
    yaml = pytest.importorskip("yaml")
    basis = yaml.safe_load(COMPOSE.read_text(encoding="utf-8"))
    ci = yaml.safe_load((COMPOSE.parent / "ci" / "compose-proxy.yml").read_text(encoding="utf-8"))
    subnetz = ipaddress.ip_network(basis["networks"]["whisperloom-net"]["ipam"]["config"][0]["subnet"])
    fake = ipaddress.ip_address(ci["services"]["fake-upstream"]["networks"]["whisperloom-net"]["ipv4_address"])
    freigabe = ipaddress.ip_network(ci["services"]["whisperloom-server"]["environment"]["WL_UPSTREAM_ALLOW"])
    assert fake in subnetz and freigabe == ipaddress.ip_network(f"{fake}/32")


def test_warnung_beim_start_an_nicht_loopback_ohne_vertraute_proxys(einst, capsys):
    cli.serve_warnen(einst, "0.0.0.0")  # noqa: S104 (Docker-Standard, Test der Warnung)
    fehler = capsys.readouterr().err
    assert "WL_CLIENT_IP_PROXIES" in fehler and fehler.startswith("warnung:")


@pytest.mark.parametrize("basis", ["https://wl.example.com", "http://192.168.1.5:8080", "http://[::1"])
@pytest.mark.parametrize("host", ["127.0.0.1", "::1", "localhost"])
def test_warnung_an_loopback_wenn_die_basis_url_nicht_lokal_ist(tmp_path, uhr, capsys, host, basis):
    """README-Hauptfall: Caddy/nginx auf demselben Rechner leitet an 127.0.0.1 weiter, alle Besucher teilen diese Adresse."""
    cli.serve_warnen(neue_einst(tmp_path, uhr, basis_url=basis), host)
    fehler = capsys.readouterr().err
    assert fehler.startswith(f"warnung: WL_BASE_URL {basis} ") and "WL_CLIENT_IP_PROXIES" in fehler


def test_serve_warnt_beim_start_und_startet_trotzdem(tmp_path, uhr, capsys, monkeypatch):
    """Der Weg über die Befehlszeile; mit kaputter Datei kommt keine Warnung (test_dateimodus: erste Zeile „fehler: “)."""
    import uvicorn

    gestartet = []
    monkeypatch.setattr(uvicorn, "run", lambda app, **kw: gestartet.append(kw["host"]))
    assert cli.main(["serve", "--host", "127.0.0.1"], neue_einst(tmp_path, uhr, basis_url="https://wl.example.com")) == 0
    assert gestartet == ["127.0.0.1"]
    assert capsys.readouterr().err.startswith("warnung: WL_BASE_URL https://wl.example.com ")


@pytest.mark.parametrize("proxys", [{}, {"client_ip_proxies": netze_lesen("10.9.9.9/32")},
                                    {"vertraute_proxies": netze_lesen("10.9.9.9/32")}], ids=["ohne", "client_ip", "vertraut"])
def test_warnung_bei_local_only_raet_vom_proxy_ab(tmp_path, uhr, capsys, proxys):
    """Auch mit eingetragenem Proxy (Nr. 109): Ist es der falsche, gilt der wirkliche weiter als lokal."""
    einst = neue_einst(tmp_path, uhr, anmeldearten=("local_only",), basis_url="https://wl.example.com", **proxys)
    cli.serve_warnen(einst, "127.0.0.1")
    fehler = capsys.readouterr().err
    assert fehler.startswith("warnung: ") and "local_only nie hinter einem Reverse-Proxy" in fehler
    assert "WL_CLIENT_IP_PROXIES" not in fehler
    # Die lokale Adresse hilft nur ohne Proxy: Mit ihr verschwände die Warnung, die Lücke bliebe.
    assert "Steht ein Proxy davor, eine andere Anmeldeart wählen; sonst WL_BASE_URL" in fehler


@pytest.mark.parametrize("basis", ["http://127.0.0.1:8080", "http://localhost:8080", "http://[::1]:8080"])
@pytest.mark.parametrize("host", ["127.0.0.1", "::1", "[::1]", "localhost"])
def test_keine_warnung_an_loopback_mit_lokaler_basis_url(tmp_path, uhr, capsys, host, basis):
    cli.serve_warnen(neue_einst(tmp_path, uhr, basis_url=basis), host)
    assert capsys.readouterr().err == ""


@pytest.mark.parametrize("host, proxys", [("127.0.0.1", "127.0.0.1/32"), ("0.0.0.0", "172.30.0.1/32")])  # noqa: S104
@pytest.mark.parametrize("feld", ["vertraute_proxies", "client_ip_proxies"])
def test_keine_warnung_mit_vertrautem_proxy(tmp_path, uhr, capsys, host, proxys, feld):
    cli.serve_warnen(neue_einst(tmp_path, uhr, **{feld: netze_lesen(proxys)}), host)
    assert capsys.readouterr().err == ""
