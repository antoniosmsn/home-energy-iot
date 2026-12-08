"""Configuración desde el entorno o el archivo .env de la raíz del monorepo (el entorno tiene prioridad)."""

import os
from collections.abc import Mapping
from dataclasses import dataclass
from pathlib import Path


# Máximo del contrato MQTT v1 dividido entre la variación máxima de RF-07 (+10 %).
POTENCIA_BASE_MAXIMA_W = 999_999.99 / 1.1


@dataclass(frozen=True)
class SimulatorConfig:
    mqtt_host: str
    mqtt_port: int
    mqtt_user: str | None
    mqtt_password: str | None
    mqtt_ca_file: Path | None
    hogar_id: int
    dispositivo_id: int
    potencia_base_w: float


def _buscar_env(desde: Path) -> Path | None:
    for d in [desde, *desde.parents]:
        if (d / ".env").is_file():
            return d / ".env"
    return None


def _leer_env(archivo: Path) -> dict[str, str]:
    valores: dict[str, str] = {}
    for linea in archivo.read_text(encoding="utf-8").splitlines():
        t = linea.strip()
        if not t or t.startswith("#") or "=" not in t:
            continue
        clave, valor = t.split("=", 1)
        valor = valor.strip()
        if len(valor) >= 2 and valor[0] == valor[-1] and valor[0] in "\"'":
            valor = valor[1:-1]
        valores[clave.strip()] = valor
    return valores


def load_config(start: Path | None = None, environ: Mapping[str, str] | None = None) -> SimulatorConfig:
    environ = os.environ if environ is None else environ
    archivo = _buscar_env((start or Path.cwd()).resolve())
    valores = _leer_env(archivo) if archivo else {}
    entorno = {k: v for k, v in environ.items() if v}
    valores.update(entorno)

    # Una ruta relativa se interpreta desde donde se definió: la raíz del .env o el directorio actual.
    ca = valores.get("MQTT_CA_FILE")
    ca_path: Path | None = None
    if ca:
        ca_path = Path(ca)
        if not ca_path.is_absolute():
            base = Path.cwd() if "MQTT_CA_FILE" in entorno or archivo is None else archivo.parent
            ca_path = base / ca_path

    potencia_base_w = float(valores.get("SKELETON_POTENCIA_BASE_W", "150"))
    if not 0 < potencia_base_w <= POTENCIA_BASE_MAXIMA_W:
        raise ValueError(
            f"SKELETON_POTENCIA_BASE_W debe estar entre 0 y {POTENCIA_BASE_MAXIMA_W:.2f} W "
            "para que la variación de ±10 % respete el máximo del contrato (999999.99 W)."
        )

    return SimulatorConfig(
        mqtt_host=valores.get("MQTT_HOST", "localhost"),
        mqtt_port=int(valores.get("MQTT_PORT", "8883")),
        mqtt_user=valores.get("MQTT_SIMULATOR_USER"),
        mqtt_password=valores.get("MQTT_SIMULATOR_PASSWORD"),
        mqtt_ca_file=ca_path,
        hogar_id=int(valores.get("SKELETON_HOGAR_ID", "1")),
        dispositivo_id=int(valores.get("SKELETON_DISPOSITIVO_ID", "1")),
        potencia_base_w=potencia_base_w,
    )
