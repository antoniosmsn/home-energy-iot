"""Mensaje de telemetría v1 (sección XVI-G-2 del paper; contracts/mqtt/telemetry.v1.schema.json)."""

import uuid
from datetime import UTC, datetime
from decimal import ROUND_HALF_UP, Decimal

SCHEMA_VERSION = 1


def telemetry_topic(hogar_id: int, dispositivo_id: int) -> str:
    return f"energy/v1/telemetry/{hogar_id}/{dispositivo_id}"


def iso_utc(instante: datetime) -> str:
    """ISO 8601 en UTC con milisegundos y sufijo Z (el backend rechaza fechas sin zona)."""
    if instante.tzinfo is None:
        raise ValueError("El instante debe tener zona horaria")
    return instante.astimezone(UTC).isoformat(timespec="milliseconds").replace("+00:00", "Z")


def build_telemetry_message(
    hogar_id: int,
    dispositivo_id: int,
    potencia_w: Decimal,
    instante_utc: datetime,
    revision: int,
    sesion_simulacion_id: str | None = None,
    enviado_utc: datetime | None = None,
) -> dict:
    """Una muestra de potencia instantánea en W. ``sesion_simulacion_id`` None = contexto normal."""
    potencia = Decimal(potencia_w).quantize(Decimal("0.01"), rounding=ROUND_HALF_UP)
    return {
        "schemaVersion": SCHEMA_VERSION,
        "mensajeId": str(uuid.uuid4()),
        "hogarId": hogar_id,
        "dispositivoId": dispositivo_id,
        "sesionSimulacionId": sesion_simulacion_id,
        "revision": revision,
        "instanteUtc": iso_utc(instante_utc),
        "potenciaW": float(potencia),
        "enviadoUtc": iso_utc(enviado_utc or datetime.now(UTC)),
    }
