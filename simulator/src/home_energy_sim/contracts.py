"""Mensajes de aprovisionamiento, sincronización y estado (XVI-G-3, XVI-G-5; contracts/mqtt)."""

import uuid
from datetime import UTC, datetime

from .messages import SCHEMA_VERSION, iso_utc

DEVICES_CONFIG = "energy/v1/devices/config"
DEVICES_ACK = "energy/v1/devices/ack"
SYNC_REQUEST = "energy/v1/devices/sync/request"
SYNC_RESPONSE = "energy/v1/devices/sync/response"
SIMULATOR_STATUS = "energy/v1/simulator/status"

SUSCRIPCIONES = (DEVICES_CONFIG, SYNC_RESPONSE)


def _base(enviado_utc: datetime | None) -> dict:
    return {"schemaVersion": SCHEMA_VERSION, "mensajeId": str(uuid.uuid4())}


def _enviado(enviado_utc: datetime | None) -> str:
    return iso_utc(enviado_utc or datetime.now(UTC))


def build_ack(operacion_id: str, dispositivo_id: int, revision: int, resultado: str, error: str | None = None,
              enviado_utc: datetime | None = None) -> dict:
    """resultado: applied | ignored | error. El error se recorta a los 200 caracteres del contrato."""
    m = {**_base(enviado_utc), "operacionId": operacion_id, "dispositivoId": dispositivo_id, "revision": revision,
         "resultado": resultado, "enviadoUtc": _enviado(enviado_utc)}
    if error:
        m["error"] = error[:200]
    return m


def build_sync_request(solicitud_id: str, enviado_utc: datetime | None = None) -> dict:
    return {**_base(enviado_utc), "solicitudId": solicitud_id, "enviadoUtc": _enviado(enviado_utc)}


def build_status(instancias_activas: int, contextos_activos: int, estado: str, enviado_utc: datetime | None = None) -> dict:
    """estado: online | offline (el LWT)."""
    return {**_base(enviado_utc), "instanciasActivas": instancias_activas, "contextosActivos": contextos_activos,
            "estado": estado, "enviadoUtc": _enviado(enviado_utc)}
