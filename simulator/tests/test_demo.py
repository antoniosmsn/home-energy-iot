"""Demostraciones aceleradas en Python (RF-35, RNF-16; XVI-G-5; H-020): tiempo virtual, crédito y órdenes start/stop."""

import asyncio
import random
import uuid
from datetime import UTC, datetime, timedelta

import pytest

from home_energy_sim.clock import FakeClock
from home_energy_sim.contracts import SIMULATIONS_ACK, SIMULATIONS_CONFIG, SIMULATIONS_TICK_ACK, SYNC_RESPONSE
from home_energy_sim.demo import CREDITO_PASOS, DemoSession
from home_energy_sim.manager import SensorManager
from home_energy_sim.virtual_clock import VirtualClock

from .conftest import INICIO, ManualClock, RecordingPublisher, settle

INICIO_VIRTUAL = datetime(2026, 12, 7, 6, 0, 0, tzinfo=UTC)  # 00:00 hora local


def _snapshot(dispositivo: int = 7, potencia: float = 1000.0, escenario: str = "normal", revision: int = 1) -> dict:
    return {"hogarId": 1, "dispositivoId": dispositivo, "revision": revision,
            "config": {"potenciaBaseW": potencia, "variacionPct": 0, "periodosUso": ["00:00-24:00"], "escenario": escenario,
                       "estadoConfirmado": None, "bloqueadoPorLimite": False, "protegido": True}}


def _sesion(publisher, clock, velocidad: int = 60, snapshots: list[dict] | None = None, desde_tick: int = 0,
            sesion: str | None = None) -> DemoSession:
    return DemoSession(sesion or str(uuid.uuid4()), 1, velocidad, INICIO_VIRTUAL, 1, snapshots or [_snapshot()], publisher, clock,
                       random.Random(1), desde_tick=desde_tick)


def _start(sesion: str, velocidad: int = 60, snapshots: list[dict] | None = None, operacion: str | None = None) -> dict:
    return {"schemaVersion": 1, "mensajeId": str(uuid.uuid4()), "operacionId": operacion or str(uuid.uuid4()),
            "sesionSimulacionId": sesion, "hogarId": 1, "accion": "start", "velocidad": velocidad,
            "inicioVirtualUtc": "2026-12-07T06:00:00.000Z", "deviceSnapshots": snapshots or [_snapshot()], "revision": 1,
            "tickConfirmado": None, "enviadoUtc": "2026-12-08T18:00:00.000Z"}


def _orden(sesion: str, accion: str, tick: int | None = None) -> dict:
    m = _start(sesion)
    return {**m, "accion": accion, "deviceSnapshots": [], "tickConfirmado": tick}


def test_reloj_virtual_avanza_5_s_por_paso_y_espera_segun_la_velocidad():
    reloj = VirtualClock(INICIO_VIRTUAL, 360)

    assert reloj.instante(0) == INICIO_VIRTUAL
    assert reloj.instante(720) == INICIO_VIRTUAL + timedelta(hours=1)
    assert reloj.espera_real == pytest.approx(5 / 360)


@pytest.mark.parametrize("velocidad", [1, 60, 360, 1440])
async def test_cp19_generador_produce_721_muestras_a_5_s_virtuales(velocidad):
    publisher = RecordingPublisher()
    clock = FakeClock(INICIO)
    demo = _sesion(publisher, clock, velocidad)

    def confirmar(_ahora):
        for p in publisher.en(SIMULATIONS_TICK_ACK):
            demo.confirmar(p["tick"])

    clock.on_advance = confirmar
    tarea = asyncio.create_task(demo.run())
    while len(publisher.en("energy/v1/telemetry/")) < 721:
        await asyncio.sleep(0)
    tarea.cancel()
    await asyncio.gather(tarea, return_exceptions=True)

    muestras = publisher.en("energy/v1/telemetry/")[:721]
    instantes = [datetime.fromisoformat(m["instanteUtc"]) for m in muestras]
    assert instantes == [INICIO_VIRTUAL + timedelta(seconds=5 * i) for i in range(721)]
    assert {m["potenciaW"] for m in muestras} == {1000.0}
    assert {m["sesionSimulacionId"] for m in muestras} == {demo.sesion_id}
    real = datetime.fromisoformat(muestras[-1]["enviadoUtc"]) - datetime.fromisoformat(muestras[0]["enviadoUtc"])
    assert real.total_seconds() == pytest.approx(3600 / velocidad, abs=0.002)


async def test_credito_limita_pasos_adelantados(manual_clock: ManualClock):
    publisher = RecordingPublisher()
    demo = _sesion(publisher, manual_clock, velocidad=1440)
    tarea = asyncio.create_task(demo.run())
    await settle()

    await manual_clock.advance(10)
    pasos = sorted({p["tick"] for p in publisher.en(SIMULATIONS_TICK_ACK)})
    assert pasos == list(range(CREDITO_PASOS))
    assert demo.estado == "esperando"

    demo.confirmar(4)
    await manual_clock.advance(10)
    nuevos = sorted({p["tick"] for p in publisher.en(SIMULATIONS_TICK_ACK)})
    assert nuevos == list(range(4 + CREDITO_PASOS + 1))
    tarea.cancel()
    await asyncio.gather(tarea, return_exceptions=True)


async def test_tick_ack_declara_solo_las_muestras_publicadas(manual_clock: ManualClock):
    publisher = RecordingPublisher()
    demo = _sesion(publisher, manual_clock, snapshots=[_snapshot(7), _snapshot(8, escenario="desconectado")])
    tarea = asyncio.create_task(demo.run())
    await settle()
    tarea.cancel()
    await asyncio.gather(tarea, return_exceptions=True)

    paso = publisher.en(SIMULATIONS_TICK_ACK)[0]
    assert (paso["tick"], paso["muestras"], paso["instanteVirtualUtc"]) == (0, 1, "2026-12-07T06:00:00.000Z")
    assert [m["dispositivoId"] for m in publisher.en("energy/v1/telemetry/")] == [7]


async def test_sin_confirmacion_reenvia_los_pasos_pendientes_con_los_mismos_mensajes(manual_clock: ManualClock):
    publisher = RecordingPublisher()
    demo = _sesion(publisher, manual_clock, velocidad=1440)
    tarea = asyncio.create_task(demo.run())
    await settle()
    await manual_clock.advance(0.5)
    primeras = [m["mensajeId"] for m in publisher.en("energy/v1/telemetry/")]

    await manual_clock.advance(2.5)
    tarea.cancel()
    await asyncio.gather(tarea, return_exceptions=True)

    reenviados = [p["tick"] for p in publisher.en(SIMULATIONS_TICK_ACK)][CREDITO_PASOS:]
    assert reenviados == list(range(CREDITO_PASOS))
    assert [m["mensajeId"] for m in publisher.en("energy/v1/telemetry/")] == primeras * 2


async def test_manager_inicia_la_demostracion_con_start_y_acusa(publisher: RecordingPublisher, manual_clock: ManualClock):
    manager = SensorManager(publisher, manual_clock)
    sesion, op = str(uuid.uuid4()), str(uuid.uuid4())

    manager.handle_message(SIMULATIONS_CONFIG, _start(sesion, operacion=op))
    manager.handle_message(SIMULATIONS_CONFIG, _start(sesion))
    await settle()

    acuses = publisher.en(SIMULATIONS_ACK)
    assert [(a["operacionId"], a["resultado"]) for a in acuses][0] == (op, "applied")
    assert acuses[1]["resultado"] == "ignored"
    assert manager.contextos_activos == 1
    assert publisher.en("energy/v1/telemetry/")[0]["sesionSimulacionId"] == sesion
    await manager.close()


async def test_manager_start_invalido_acusa_error(publisher: RecordingPublisher, manual_clock: ManualClock):
    manager = SensorManager(publisher, manual_clock)

    manager.handle_message(SIMULATIONS_CONFIG, {**_start(str(uuid.uuid4())), "velocidad": 2})

    assert publisher.en(SIMULATIONS_ACK)[0]["resultado"] == "error"
    assert manager.contextos_activos == 0


async def test_manager_avance_da_credito_y_stop_detiene(publisher: RecordingPublisher, manual_clock: ManualClock):
    manager = SensorManager(publisher, manual_clock)
    sesion = str(uuid.uuid4())
    manager.handle_message(SIMULATIONS_CONFIG, _start(sesion, velocidad=1440))
    await settle()
    await manual_clock.advance(1)
    assert len(publisher.en(SIMULATIONS_TICK_ACK)) == CREDITO_PASOS

    manager.handle_message(SIMULATIONS_CONFIG, _orden(sesion, "avance", tick=20))
    await settle()
    await manual_clock.advance(1)
    assert max(p["tick"] for p in publisher.en(SIMULATIONS_TICK_ACK)) == 20 + CREDITO_PASOS

    manager.handle_message(SIMULATIONS_CONFIG, _orden(sesion, "stop"))
    antes = len(publisher.en("energy/v1/telemetry/"))
    await manual_clock.advance(5)
    assert len(publisher.en("energy/v1/telemetry/")) == antes
    assert [a["resultado"] for a in publisher.en(SIMULATIONS_ACK)] == ["applied", "applied"]
    assert manager.contextos_activos == 0
    await manager.close()


async def test_sync_reanuda_las_sesiones_vigentes_y_detiene_las_demas(publisher: RecordingPublisher, manual_clock: ManualClock):
    manager = SensorManager(publisher, manual_clock)
    vieja, vigente = str(uuid.uuid4()), str(uuid.uuid4())
    manager.handle_message(SIMULATIONS_CONFIG, _start(vieja))
    await settle()
    manager.request_sync()
    solicitud = publisher.en("energy/v1/devices/sync/request")[-1]["solicitudId"]

    manager.handle_message(SYNC_RESPONSE, {
        "schemaVersion": 1, "mensajeId": str(uuid.uuid4()), "solicitudId": solicitud, "inventarioRevision": 1, "devices": [],
        "activeSimulations": [{"sesionSimulacionId": vigente, "hogarId": 1, "velocidad": 60, "inicioVirtualUtc": "2026-12-07T06:00:00.000Z",
                               "revision": 1, "tickConfirmado": 9, "deviceSnapshots": [_snapshot()]}],
        "enviadoUtc": "2026-12-08T18:00:00.000Z"})
    publisher.publicados.clear()
    await manual_clock.advance(0.1)

    pasos = publisher.en(SIMULATIONS_TICK_ACK)
    assert {p["sesionSimulacionId"] for p in pasos} == {vigente}
    assert pasos[0]["tick"] == 10
    assert manager.contextos_activos == 1
    await manager.close()


async def test_baja_de_un_dispositivo_lo_quita_de_la_demostracion(publisher: RecordingPublisher, manual_clock: ManualClock):
    manager = SensorManager(publisher, manual_clock)
    sesion = str(uuid.uuid4())
    manager.handle_message(SIMULATIONS_CONFIG, _start(sesion, snapshots=[_snapshot(7), _snapshot(8)]))
    await settle()

    manager.handle_message("energy/v1/devices/config", {"schemaVersion": 1, "mensajeId": str(uuid.uuid4()), "operacionId": str(uuid.uuid4()),
                                                        "hogarId": 1, "dispositivoId": 8, "revision": 3, "accion": "delete", "config": None,
                                                        "enviadoUtc": "2026-12-08T18:00:00.000Z"})
    publisher.publicados.clear()
    await manual_clock.advance(1)

    assert {m["dispositivoId"] for m in publisher.en("energy/v1/telemetry/")} == {7}
    await manager.close()


async def test_start_y_stop_durante_la_sync_se_aplican_despues_de_reconciliar(publisher: RecordingPublisher, manual_clock: ManualClock):
    manager = SensorManager(publisher, manual_clock)
    detenida, nueva = str(uuid.uuid4()), str(uuid.uuid4())
    manager.handle_message(SIMULATIONS_CONFIG, _start(detenida))
    await settle()
    manager.request_sync()
    solicitud = publisher.en("energy/v1/devices/sync/request")[-1]["solicitudId"]
    instantanea = {"sesionSimulacionId": detenida, "hogarId": 1, "velocidad": 60, "inicioVirtualUtc": "2026-12-07T06:00:00.000Z",
                   "revision": 1, "tickConfirmado": None, "deviceSnapshots": [_snapshot()]}

    manager.handle_message(SIMULATIONS_CONFIG, _orden(detenida, "stop"))
    manager.handle_message(SIMULATIONS_CONFIG, _start(nueva))
    manager.handle_message(SYNC_RESPONSE, {
        "schemaVersion": 1, "mensajeId": str(uuid.uuid4()), "solicitudId": solicitud, "inventarioRevision": 1, "devices": [],
        "activeSimulations": [instantanea], "enviadoUtc": "2026-12-08T18:00:00.000Z"})
    await settle()

    assert set(manager.demos) == {nueva}
    assert [a["resultado"] for a in publisher.en(SIMULATIONS_ACK)] == ["applied", "applied", "applied"]
    await manager.close()


async def test_start_reentregado_despues_del_stop_no_revive_la_demostracion(publisher: RecordingPublisher, manual_clock: ManualClock):
    manager = SensorManager(publisher, manual_clock)
    sesion = str(uuid.uuid4())
    start = _start(sesion)
    manager.handle_message(SIMULATIONS_CONFIG, start)
    await settle()
    manager.handle_message(SIMULATIONS_CONFIG, _orden(sesion, "stop"))

    manager.handle_message(SIMULATIONS_CONFIG, start)          # duplicado QoS 1 que llega tarde
    await settle()

    assert manager.contextos_activos == 0
    assert publisher.en(SIMULATIONS_ACK)[-1]["resultado"] == "ignored"
    await manager.close()
