"""Pruebas de generate-dev-certs.sh: los certificados de servidor siempre quedan firmados por la CA local vigente."""

import os
import shutil
import stat
import subprocess
from pathlib import Path

import pytest

SCRIPT = Path(__file__).resolve().parents[2] / "certs" / "generate-dev-certs.sh"
BASH = shutil.which("bash")
OPENSSL = shutil.which("openssl")

pytestmark = pytest.mark.skipif(not BASH or not OPENSSL, reason="requiere bash y openssl")


def generar(carpeta: Path) -> Path:
    destino = carpeta / "generate-dev-certs.sh"
    shutil.copy(SCRIPT, destino)
    subprocess.run([BASH, destino.name], cwd=carpeta, check=True, capture_output=True)
    return carpeta / "out"


def firmado_por_la_ca(out: Path, nombre: str) -> bool:
    r = subprocess.run([OPENSSL, "verify", "-CAfile", "ca.crt", f"{nombre}.crt"], cwd=out, capture_output=True, text=True)
    return r.returncode == 0


def corresponde_a_su_clave(out: Path, nombre: str) -> bool:
    def publica(*args: str) -> bytes:
        return subprocess.run([OPENSSL, *args], cwd=out, capture_output=True, check=True).stdout

    return publica("x509", "-in", f"{nombre}.crt", "-noout", "-pubkey") == publica("pkey", "-in", f"{nombre}.key", "-pubout")


def test_sin_cambios_conserva_los_certificados(tmp_path):
    out = generar(tmp_path)
    antes = (out / "web.crt").read_bytes()

    generar(tmp_path)

    assert (out / "web.crt").read_bytes() == antes


@pytest.mark.parametrize("borrado", ["ca.crt", "ca.key"])
def test_una_ca_nueva_reemite_los_certificados_de_servidor(tmp_path, borrado):
    out = generar(tmp_path)
    (out / borrado).unlink()

    generar(tmp_path)

    for nombre in ("server", "web"):
        assert firmado_por_la_ca(out, nombre), nombre
        assert corresponde_a_su_clave(out, nombre), nombre


def test_una_clave_que_no_corresponde_reemite_su_certificado(tmp_path):
    out = generar(tmp_path)
    (out / "web.key").write_bytes((out / "server.key").read_bytes())

    generar(tmp_path)

    assert corresponde_a_su_clave(out, "web")
    assert firmado_por_la_ca(out, "web")


@pytest.mark.skipif(os.name == "nt", reason="chmod no aplica en Windows")
def test_solo_la_clave_del_broker_es_legible_por_otros(tmp_path):
    out = generar(tmp_path)

    # Mosquitto lee server.key con un usuario no root; Nginx lee web.key como root, y la clave de la CA no se monta.
    assert stat.S_IMODE((out / "server.key").stat().st_mode) == 0o644
    assert stat.S_IMODE((out / "web.key").stat().st_mode) == 0o600
    assert stat.S_IMODE((out / "ca.key").stat().st_mode) & 0o077 == 0
