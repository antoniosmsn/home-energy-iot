"""Mensaje de telemetría v1 (sección XVI-G-2; RF-08)."""

import uuid
from datetime import UTC, datetime
from decimal import Decimal

from home_energy_sim.messages import build_telemetry_message, telemetry_topic

INSTANTE = datetime(2026, 12, 7, 18, 0, 0, tzinfo=UTC)


def test_mensaje_tiene_campos_de_XVI_G2():
    a = build_telemetry_message(1, 7, Decimal("482.37"), INSTANTE, revision=1)
    b = build_telemetry_message(1, 7, Decimal("482.37"), INSTANTE, revision=1)

    assert set(a) == {
        "schemaVersion", "mensajeId", "hogarId", "dispositivoId", "sesionSimulacionId",
        "revision", "instanteUtc", "potenciaW", "enviadoUtc",
    }
    assert a["schemaVersion"] == 1
    assert uuid.UUID(a["mensajeId"]).version == 4
    assert a["mensajeId"] != b["mensajeId"]
    assert (a["hogarId"], a["dispositivoId"], a["revision"]) == (1, 7, 1)
    assert a["instanteUtc"] == "2026-12-07T18:00:00.000Z"
    assert a["enviadoUtc"].endswith("Z")
    assert a["potenciaW"] == 482.37
    assert a["sesionSimulacionId"] is None


def test_instante_con_otra_zona_horaria_se_convierte_a_UTC():
    from datetime import timedelta, timezone

    costa_rica = datetime(2026, 12, 7, 12, 0, 0, tzinfo=timezone(timedelta(hours=-6)))

    m = build_telemetry_message(1, 7, Decimal("1"), costa_rica, revision=1)

    assert m["instanteUtc"] == "2026-12-07T18:00:00.000Z"


def test_topic_formato():
    assert telemetry_topic(1, 7) == "energy/v1/telemetry/1/7"
