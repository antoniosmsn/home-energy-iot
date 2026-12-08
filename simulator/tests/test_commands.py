"""Órdenes de encendido y apagado en Python (RF-24, RF-25; XVI-G-4; CP-08 y CP-21 del lado del simulador)."""

import random
import uuid
from datetime import timedelta

import pytest

from home_energy_sim.contracts import SIMULATIONS_CONFIG, command_ack_topic, command_topic
from home_energy_sim.manager import SensorManager
from home_energy_sim.messages import iso_utc

from .conftest import INICIO, settle
from .test_demo import _snapshot, _start
from .test_manager import _config

ACK = "energy/v1/devices/command-ack/"


def _comando(accion="apagar", secuencia=1, origen="manual", dispositivo=7, sesion=None, comando=None, expira=INICIO + timedelta(seconds=10),
             desbloqueo=False):
    return {"schemaVersion": 1, "mensajeId": str(uuid.uuid4()), "comandoId": comando or str(uuid.uuid4()), "hogarId": 1,
            "dispositivoId": dispositivo, "sesionSimulacionId": sesion, "revision": 1, "secuencia": secuencia, "accion": accion,
            "origen": origen, "desbloqueo": desbloqueo, "expiraUtc": iso_utc(expira), "enviadoUtc": iso_utc(INICIO)}


def _crear(publisher, manual_clock, modo="normal") -> SensorManager:
    return SensorManager(publisher, manual_clock, lambda _: random.Random(1), modo_comandos=modo)


@pytest.fixture
async def manager(publisher, manual_clock):
    m = _crear(publisher, manual_clock)
    m.apply_config(_config(base=100))
    await settle()
    yield m
    await m.close()


def _acuses(publisher) -> list[dict]:
    return publisher.en(ACK)


def test_topicos_de_comandos():
    assert command_topic(1, 7) == "energy/v1/devices/command/1/7"
    assert command_ack_topic(1, 7) == "energy/v1/devices/command-ack/1/7"


async def test_apagar_publica_0_W_y_acusa_applied(manager, publisher, manual_clock):
    msg = _comando("apagar")
    manager.handle_message(command_topic(1, 7), msg)

    ack = _acuses(publisher)[-1]
    assert (ack["comandoId"], ack["resultado"], ack["estadoConfirmado"], ack["secuencia"]) == (msg["comandoId"], "applied", False, 1)
    assert ack["instanteAplicacionUtc"] is not None and ack["sesionSimulacionId"] is None
    publisher.publicados.clear()
    await manual_clock.advance(5)
    assert [m["potenciaW"] for m in publisher.en("energy/v1/telemetry/")] == [0.0]


async def test_comando_duplicado_responde_el_mismo_acuse_sin_reaplicar(manager, publisher):
    apagar = _comando("apagar", secuencia=1)
    manager.handle_message(command_topic(1, 7), apagar)
    manager.handle_message(command_topic(1, 7), _comando("encender", secuencia=2))
    manager.handle_message(command_topic(1, 7), apagar)  # reentrega del primero

    a = _acuses(publisher)
    assert [x["resultado"] for x in a] == ["applied", "applied", "applied"]
    assert a[2]["mensajeId"] == a[0]["mensajeId"] and a[2]["estadoConfirmado"] is False
    assert manager.instances[7].control.encendido  # el duplicado no volvió a apagar


async def test_secuencia_vieja_responde_error(manager, publisher):
    manager.handle_message(command_topic(1, 7), _comando("apagar", secuencia=5))
    manager.handle_message(command_topic(1, 7), _comando("encender", secuencia=4))

    ack = _acuses(publisher)[-1]
    assert (ack["resultado"], ack["estadoConfirmado"], ack["instanteAplicacionUtc"]) == ("error", False, None)
    assert "secuencia" in ack["error"]
    assert not manager.instances[7].control.encendido


async def test_comando_vencido_responde_error(manager, publisher):
    manager.handle_message(command_topic(1, 7), _comando("apagar", expira=INICIO - timedelta(milliseconds=1)))

    ack = _acuses(publisher)[-1]
    assert ack["resultado"] == "error" and "vencid" in ack["error"]
    assert manager.instances[7].control.encendido


async def test_contexto_inexistente_responde_error(manager, publisher):
    manager.handle_message(command_topic(1, 99), _comando(dispositivo=99))
    manager.handle_message(command_topic(1, 7), _comando(sesion=str(uuid.uuid4())))

    a = _acuses(publisher)
    assert [(x["dispositivoId"], x["resultado"]) for x in a] == [(99, "error"), (7, "error")]
    assert all("contexto" in x["error"] for x in a)


async def test_apagado_por_limite_bloquea_y_encender_desbloquea(manager, publisher):
    control = manager.instances[7].control
    manager.handle_message(command_topic(1, 7), _comando("apagar", secuencia=1, origen="limite"))
    assert (control.encendido, control.bloqueado) == (False, True)

    manager.handle_message(command_topic(1, 7), _comando("encender", secuencia=2, desbloqueo=True))
    assert (control.encendido, control.bloqueado, control.secuencia) == (True, False, 2)


async def test_encender_sin_desbloqueo_no_enciende_un_equipo_bloqueado(manager, publisher):
    # El backend pudo no enterarse aún del bloqueo (acuse del apagado tardío) y crear un encendido por horario: el
    # simulador, que sí aplicó el apagado por límite, no reenciende el equipo (RNF-13, CP-07).
    control = manager.instances[7].control
    manager.handle_message(command_topic(1, 7), _comando("apagar", secuencia=1, origen="limite"))
    manager.handle_message(command_topic(1, 7), _comando("encender", secuencia=2, origen="horario"))

    ack = _acuses(publisher)[-1]
    assert (ack["resultado"], ack["estadoConfirmado"]) == ("error", False)
    assert "bloqueado" in ack["error"]
    assert (control.encendido, control.bloqueado, control.secuencia) == (False, True, 1)


async def test_comando_de_demostracion_no_toca_la_instancia_normal(manager, publisher):
    sesion = str(uuid.uuid4())
    manager.handle_message(SIMULATIONS_CONFIG, _start(sesion, snapshots=[_snapshot(7)]))
    await settle()

    manager.handle_message(command_topic(1, 7), _comando("apagar", origen="limite", sesion=sesion))

    ack = _acuses(publisher)[-1]
    assert (ack["resultado"], ack["sesionSimulacionId"]) == ("applied", sesion)
    assert not manager.demos[sesion].controles[7].encendido
    assert manager.instances[7].control.encendido


async def test_modo_sin_acuse_no_publica(publisher, manual_clock):
    m = _crear(publisher, manual_clock, "sin_acuse")
    m.apply_config(_config())
    m.handle_message(command_topic(1, 7), _comando("apagar"))

    assert _acuses(publisher) == []
    assert m.instances[7].control.encendido
    await m.close()


async def test_modo_error_acusa_error(publisher, manual_clock):
    m = _crear(publisher, manual_clock, "error")
    m.apply_config(_config())
    m.handle_message(command_topic(1, 7), _comando("apagar"))

    ack = _acuses(publisher)[-1]
    assert ack["resultado"] == "error"
    assert m.instances[7].control.encendido
    await m.close()


async def test_config_con_secuencia_menor_no_pisa_el_estado(manager, publisher):
    manager.handle_message(command_topic(1, 7), _comando("apagar", secuencia=3))

    vieja = _config(revision=2)
    vieja["config"].update(estadoConfirmado=True, secuenciaAplicada=2)
    manager.apply_config(vieja)
    assert not manager.instances[7].control.encendido

    # Misma revisión, pero el backend ya registró una secuencia igual o mayor: se adopta su estado.
    nueva = _config(revision=2)
    nueva["config"].update(estadoConfirmado=True, bloqueadoPorLimite=False, secuenciaAplicada=4)
    assert manager.apply_config(nueva)["resultado"] == "ignored"
    assert (manager.instances[7].control.encendido, manager.instances[7].control.secuencia) == (True, 4)


async def test_error_de_contexto_se_repite_aunque_el_contexto_aparezca_despues(manager, publisher):
    # El backend toma el primer acuse como definitivo: una reentrega no puede aplicarse después de un error.
    orden = _comando("apagar", dispositivo=8)
    manager.handle_message(command_topic(1, 8), orden)
    manager.apply_config(_config(dispositivo=8))
    manager.handle_message(command_topic(1, 8), orden)

    a = _acuses(publisher)
    assert [x["resultado"] for x in a] == ["error", "error"] and a[0]["mensajeId"] == a[1]["mensajeId"]
    assert manager.instances[8].control.encendido


async def test_reentrega_despues_del_stop_repite_el_acuse_aplicado(manager, publisher):
    sesion = str(uuid.uuid4())
    manager.handle_message(SIMULATIONS_CONFIG, _start(sesion, snapshots=[_snapshot(7)]))
    await settle()
    orden = _comando("apagar", sesion=sesion)
    manager.handle_message(command_topic(1, 7), orden)
    manager.handle_message(SIMULATIONS_CONFIG, {**_start(sesion), "accion": "stop", "deviceSnapshots": []})
    manager.handle_message(command_topic(1, 7), orden)

    a = _acuses(publisher)
    assert [x["resultado"] for x in a] == ["applied", "applied"] and a[0]["mensajeId"] == a[1]["mensajeId"]


async def test_demo_aplica_apagado_en_la_copia(manager, publisher, manual_clock):
    sesion = str(uuid.uuid4())
    manager.handle_message(SIMULATIONS_CONFIG, _start(sesion, snapshots=[_snapshot(7, potencia=1000.0)]))
    await settle()

    manager.handle_message(command_topic(1, 7), _comando("apagar", origen="limite", sesion=sesion))
    previos = {m["mensajeId"] for m in publisher.en("energy/v1/telemetry/")}
    await manual_clock.advance(5)

    # Los pasos sin confirmar se reenvían idénticos (contrapresión): solo cuentan los mensajes nuevos.
    muestras = [m for m in publisher.en("energy/v1/telemetry/") if m["mensajeId"] not in previos]
    demo = [m["potenciaW"] for m in muestras if m["sesionSimulacionId"] == sesion]
    normal = [m["potenciaW"] for m in muestras if m["sesionSimulacionId"] is None]
    assert demo and set(demo) == {0.0}
    assert normal and all(w > 0 for w in normal)
