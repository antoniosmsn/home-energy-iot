"""Pruebas de cobertura_umbral.py: une informes Cobertura de varios proyectos de prueba (RNF-13)."""

import subprocess
import sys
from pathlib import Path

SCRIPT = Path(__file__).resolve().parents[1] / "cobertura_umbral.py"


def informe(tmp_path, nombre, lineas):
    clases = "".join(
        f'<class name="C" filename="{archivo}"><lines>'
        + "".join(f'<line number="{n}" hits="{h}"/>' for n, h in filas)
        + "</lines></class>"
        for archivo, filas in lineas.items()
    )
    p = tmp_path / nombre
    p.write_text(f'<coverage><packages><package name="M"><classes>{clases}</classes></package></packages></coverage>')
    return str(p)


def correr(*args):
    return subprocess.run([sys.executable, str(SCRIPT), *args], capture_output=True, text=True)


def test_une_las_lineas_cubiertas_por_cualquiera_de_los_informes(tmp_path):
    a = informe(tmp_path, "a.xml", {"src/X.cs": [(1, 1), (2, 0), (3, 0), (4, 0)]})
    b = informe(tmp_path, "b.xml", {"src\X.cs": [(2, 3), (3, 0), (4, 0)]})

    r = correr("50", a, b)

    assert r.returncode == 0, r.stdout + r.stderr
    assert "50.0 %" in r.stdout and "2 de 4" in r.stdout


def test_falla_por_debajo_del_umbral(tmp_path):
    a = informe(tmp_path, "a.xml", {"X.cs": [(1, 1), (2, 0), (3, 0)]})

    r = correr("80", a)

    assert r.returncode == 1
    assert "33.3 %" in r.stdout


def test_sin_informes_falla(tmp_path):
    assert correr("80").returncode != 0
