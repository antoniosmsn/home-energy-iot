"""Administración dinámica de instancias (RF-32, RNF-15; XVI-G-3, XVI-G-6; CP-14 a CP-16 del lado de Python)."""

import random
import uuid

import pytest

from home_energy_sim.manager import SensorManager

from .conftest import settle


def _config(dispositivo=7, revision=1, accion="upsert", escenario="normal", base=100, periodos=("00:00-24:00",), operacion=None):
    return {
        "schemaVersion": 1,
        "mensajeId": str(uuid.uuid4()),
        "operacionId": operacion or str(uuid.uuid4()),
        "hogarId": 1,
        "dispositivoId": dispositivo,
        "revision": revision,
        "accion": accion,
        "config": None if accion == "delete" else {
            "potenciaBaseW": base, "variacionPct": 0, "periodosUso": list(periodos), "escenario": escenario,
            "estadoConfirmado": None, "bloqueadoPorLimite": False, "protegido": False,
        },
        "enviadoUtc": "2026-12-07T18:00:00.000Z",
    }


def _sensor(dispositivo, revision, base=100):
    c = _config(dispositivo, revision, base=base)
    return {"hogarId": 1, "dispositivoId": dispositivo, "revision": revision, "config": c["config"]}


@pytest.fixture
async def manager(publisher, manual_clock):
    m = SensorManager(publisher, manual_clock, lambda _: random.Random(1))
    yield m
    await m.close()


def _acuses(publisher) -> list[tuple[int, int, str]]:
    return [(a["dispositivoId"], a["revision"], a["resultado"]) for a in publisher.en("energy/v1/devices/ack")]


async def _sincronizado(manager, publisher, devices=()):
    manager.request_sync()
    solicitud = publisher.en("energy/v1/devices/sync/request")[-1]["solicitudId"]
    manager.handle_sync_response({"schemaVersion": 1, "mensajeId": str(uuid.uuid4()), "solicitudId": solicitud,
                                  "inventarioRevision": 1, "devices": list(devices), "activeSimulations": [],
                                  "enviadoUtc": "2026-12-07T18:00:00.000Z"})
    await settle()


async def test_alta_crea_instancia_publica_y_acusa_applied_con_la_operacion(manager, publisher):
    op = str(uuid.uuid4())
    ack = manager.apply_config(_config(operacion=op))
    await settle()

    assert (ack["operacionId"], ack["dispositivoId"], ack["revision"], ack["resultado"]) == (op, 7, 1, "applied")
    assert list(manager.instances) == [7]
    assert publisher.en("energy/v1/telemetry/1/7")[0]["revision"] == 1


async def test_misma_revision_dos_veces_no_duplica_tarea(manager, publisher, manual_clock):
    c = _config()
    manager.apply_config(c)
    segundo = manager.apply_config(c)
    await settle()
    await manual_clock.advance(5)

    assert segundo["resultado"] == "ignored"
    assert manager.tareas_activas == 1
    assert len(publisher.en("energy/v1/telemetry/1/7")) == 2


async def test_revision_vieja_ignored(manager):
    manager.apply_config(_config(revision=3, base=100))
    viejo = manager.apply_config(_config(revision=2, base=999))

    assert viejo["resultado"] == "ignored"
    assert manager.instances[7].revision == 3


async def test_revision_nueva_actualiza_sin_crear_otra_tarea(manager, publisher, manual_clock):
    manager.apply_config(_config(revision=1, base=100))
    await settle()
    nuevo = manager.apply_config(_config(revision=2, base=200))
    await manual_clock.advance(5)

    assert nuevo["resultado"] == "applied"
    assert manager.tareas_activas == 1
    assert [(m["revision"], m["potenciaW"]) for m in publisher.en("energy/v1/telemetry/1/7")] == [(1, 100.0), (2, 200.0)]


async def test_baja_cancela_solo_esa_tarea(manager, publisher, manual_clock):
    manager.apply_config(_config(dispositivo=7))
    manager.apply_config(_config(dispositivo=9))
    await settle()

    ack = manager.apply_config(_config(dispositivo=7, revision=2, accion="delete"))
    await settle()
    await manual_clock.advance(10)

    assert ack["resultado"] == "applied"
    assert list(manager.instances) == [9]
    assert manager.tareas_activas == 1
    assert len(publisher.en("energy/v1/telemetry/1/7")) == 1
    assert len(publisher.en("energy/v1/telemetry/1/9")) == 3


async def test_upsert_obsoleto_despues_de_la_baja_no_revive_el_sensor(manager):
    manager.apply_config(_config(revision=1))
    manager.apply_config(_config(revision=2, accion="delete"))

    assert manager.apply_config(_config(revision=1))["resultado"] == "ignored"
    assert manager.instances == {}


async def test_reconcilia_inventario_tras_reinicio(manager, publisher):
    manager.apply_config(_config(dispositivo=5, revision=1))    # ya no vigente
    manager.apply_config(_config(dispositivo=7, revision=1, base=100))
    await settle()

    await _sincronizado(manager, publisher, [_sensor(7, 2, base=300), _sensor(8, 1)])

    assert sorted(manager.instances) == [7, 8]
    assert manager.instances[7].revision == 2
    assert manager.tareas_activas == 2


async def test_eventos_durante_sync_se_aplican_despues(manager, publisher):
    manager.request_sync()
    manager.handle_message("energy/v1/devices/config", _config(dispositivo=8, revision=2, accion="delete"))
    manager.handle_message("energy/v1/devices/config", _config(dispositivo=9, revision=1))
    assert manager.instances == {}
    assert _acuses(publisher) == []

    solicitud = publisher.en("energy/v1/devices/sync/request")[-1]["solicitudId"]
    manager.handle_message("energy/v1/devices/sync/response", {
        "schemaVersion": 1, "mensajeId": str(uuid.uuid4()), "solicitudId": solicitud, "inventarioRevision": 1,
        "devices": [_sensor(8, 1)], "activeSimulations": [], "enviadoUtc": "2026-12-07T18:00:00.000Z"})
    await settle()

    # La baja posterior a la instantánea prevalece sobre el alta obsoleta de la instantánea.
    assert sorted(manager.instances) == [9]
    assert sorted(_acuses(publisher)) == [(8, 2, "applied"), (9, 1, "applied")]


async def test_respuesta_de_otra_solicitud_se_ignora(manager, publisher):
    manager.request_sync()
    manager.handle_sync_response({"schemaVersion": 1, "mensajeId": str(uuid.uuid4()), "solicitudId": str(uuid.uuid4()),
                                  "inventarioRevision": 1, "devices": [_sensor(8, 1)], "activeSimulations": [],
                                  "enviadoUtc": "2026-12-07T18:00:00.000Z"})

    assert manager.instances == {}
    assert manager.sincronizando


async def test_sync_sin_respuesta_se_reintenta_cada_5_s(manager, publisher, manual_clock):
    manager.request_sync()
    manager.tick()
    await manual_clock.advance(5)
    manager.tick()

    solicitudes = publisher.en("energy/v1/devices/sync/request")
    assert len(solicitudes) == 2
    assert solicitudes[0]["solicitudId"] != solicitudes[1]["solicitudId"]


async def test_excepcion_de_una_instancia_no_detiene_las_demas(manager, publisher, manual_clock):
    publisher.fallar = {7}
    manager.apply_config(_config(dispositivo=7))
    manager.apply_config(_config(dispositivo=9))
    await settle()
    await manual_clock.advance(10)

    assert len(publisher.en("energy/v1/telemetry/1/9")) == 3
    assert len(publisher.en("energy/v1/telemetry/1/7")) >= 1  # se reinició solo esa instancia
    assert manager.tareas_activas == 2


async def test_config_invalida_acusa_error_sin_crear_instancia(manager, publisher):
    c = _config(periodos=("25:00-26:00",))
    manager.handle_message("energy/v1/devices/config", c)

    assert manager.instances == {}
    a = publisher.en("energy/v1/devices/ack")[0]
    assert (a["resultado"], a["operacionId"]) == ("error", c["operacionId"])
    assert a["error"]


async def test_mensaje_sin_operacion_se_descarta_sin_acuse(manager, publisher):
    manager.handle_message("energy/v1/devices/config", {"schemaVersion": 1, "accion": "upsert"})

    assert publisher.en("energy/v1/devices/ack") == []


async def test_respuesta_tardia_a_una_solicitud_anterior_tambien_sincroniza(manager, publisher, manual_clock):
    manager.request_sync()
    primera = publisher.en("energy/v1/devices/sync/request")[0]["solicitudId"]
    await manual_clock.advance(5)
    manager.tick()  # reintento con otra solicitud
    manager.handle_message("energy/v1/devices/config", _config(dispositivo=9, revision=1))

    manager.handle_sync_response({"schemaVersion": 1, "mensajeId": str(uuid.uuid4()), "solicitudId": primera,
                                  "inventarioRevision": 1, "devices": [_sensor(8, 1)], "activeSimulations": [],
                                  "enviadoUtc": "2026-12-07T18:00:00.000Z"})
    await settle()

    assert not manager.sincronizando
    assert sorted(manager.instances) == [8, 9]
    assert _acuses(publisher) == [(9, 1, "applied")]


async def test_upsert_tardio_de_un_equipo_que_la_sync_quito_no_lo_revive(manager, publisher):
    manager.apply_config(_config(dispositivo=5, revision=1))
    await settle()
    await _sincronizado(manager, publisher, [])              # el backend ya lo dio de baja

    # Reentrega QoS 1 de la configuración vieja, posterior a la respuesta de inventario.
    manager.handle_message("energy/v1/devices/config", _config(dispositivo=5, revision=1))

    assert manager.instances == {}
