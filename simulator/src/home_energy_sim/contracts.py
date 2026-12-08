"""Mensajes de aprovisionamiento, sincronización, demostraciones y estado (XVI-G-3, XVI-G-5; contracts/mqtt)."""

import uuid
from datetime import UTC, datetime

from .messages import SCHEMA_VERSION, iso_utc

DEVICES_CONFIG = "energy/v1/devices/config"
DEVICES_ACK = "energy/v1/devices/ack"
SYNC_REQUEST = "energy/v1/devices/sync/request"
SYNC_RESPONSE = "energy/v1/devices/sync/response"
SIMULATOR_STATUS = "energy/v1/simulator/status"
SIMULATIONS_CONFIG = "energy/v1/simulations/config"
SIMULATIONS_ACK = "energy/v1/simulations/ack"
SIMULATIONS_TICK_ACK = "energy/v1/simulations/tick-ack"
COMMAND_PREFIX = "energy/v1/devices/command/"
COMMAND_FILTER = COMMAND_PREFIX + "+/+"

SUSCRIPCIONES = (DEVICES_CONFIG, SYNC_RESPONSE, SIMULATIONS_CONFIG, COMMAND_FILTER)


def command_topic(hogar_id: int, dispositivo_id: int) -> str:
    return f"{COMMAND_PREFIX}{hogar_id}/{dispositivo_id}"


def command_ack_topic(hogar_id: int, dispositivo_id: int) -> str:
    return f"energy/v1/devices/command-ack/{hogar_id}/{dispositivo_id}"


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


def build_simulation_ack(operacion_id: str, sesion_id: str, resultado: str, error: str | None = None,
                         enviado_utc: datetime | None = None) -> dict:
    """Acuse de start/stop: applied | ignored | error."""
    m = {**_base(enviado_utc), "operacionId": operacion_id, "sesionSimulacionId": sesion_id, "resultado": resultado,
         "enviadoUtc": _enviado(enviado_utc)}
    if error:
        m["error"] = error[:200]
    return m


def build_tick_ack(sesion_id: str, tick: int, instante_virtual: datetime, estado: str, comandos_pendientes: int, muestras: int,
                   enviado_utc: datetime | None = None) -> dict:
    """Paso de 5 s virtuales con la cantidad de muestras publicadas para él (H-020)."""
    return {**_base(enviado_utc), "sesionSimulacionId": sesion_id, "tick": tick, "instanteVirtualUtc": iso_utc(instante_virtual),
            "estado": estado, "comandosPendientes": comandos_pendientes, "muestras": muestras, "enviadoUtc": _enviado(enviado_utc)}


def build_command_ack(comando_id: str, hogar_id: int, dispositivo_id: int, sesion_id: str | None, revision: int, secuencia: int,
                      resultado: str, estado_confirmado: bool | None, instante_aplicacion: datetime | None, error: str | None = None,
                      enviado_utc: datetime | None = None) -> dict:
    """Acuse de una orden (XVI-G-4): applied con el estado real que quedó o error con la causa (recortada a 200)."""
    m = {**_base(enviado_utc), "comandoId": comando_id, "hogarId": hogar_id, "dispositivoId": dispositivo_id,
         "sesionSimulacionId": sesion_id, "revision": revision, "secuencia": secuencia, "resultado": resultado,
         "estadoConfirmado": estado_confirmado,
         "instanteAplicacionUtc": iso_utc(instante_aplicacion) if instante_aplicacion else None, "enviadoUtc": _enviado(enviado_utc)}
    if error:
        m["error"] = error[:200]
    return m
