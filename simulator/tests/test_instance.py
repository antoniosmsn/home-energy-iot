"""Instancia de un sensor virtual: muestras cada 5 s en grilla fija con la revisión aplicada (RF-08, RF-32)."""

import asyncio
import random
from datetime import datetime, timedelta
from decimal import Decimal

from home_energy_sim.instance import DeviceInstance
from home_energy_sim.profile import Perfil, parse_periodos

from .conftest import INICIO, settle


def _perfil(escenario="normal", base="1000") -> Perfil:
    return Perfil(Decimal(base), Decimal("0"), parse_periodos(["00:00-24:00"]), escenario, None, False, False)


async def test_publica_cada_5s_con_la_revision_aplicada(publisher, manual_clock):
    inst = DeviceInstance(1, 7, 3, _perfil(), publisher, manual_clock, random.Random(1))
    tarea = asyncio.create_task(inst.run())
    await settle()
    await manual_clock.advance(10)
    tarea.cancel()

    muestras = publisher.en("energy/v1/telemetry/1/7")
    assert [datetime.fromisoformat(m["instanteUtc"]) for m in muestras] == [INICIO + timedelta(seconds=s) for s in (0, 5, 10)]
    assert {m["revision"] for m in muestras} == {3}
    assert {m["potenciaW"] for m in muestras} == {1000.0}


async def test_nueva_revision_se_aplica_en_el_siguiente_ciclo(publisher, manual_clock):
    inst = DeviceInstance(1, 7, 1, _perfil(), publisher, manual_clock, random.Random(1))
    tarea = asyncio.create_task(inst.run())
    await settle()

    inst.actualizar(2, _perfil(base="500"))
    assert inst.revision == 2
    await manual_clock.advance(5)
    tarea.cancel()

    assert [(m["revision"], m["potenciaW"]) for m in publisher.en("energy/v1/telemetry/")] == [(1, 1000.0), (2, 500.0)]


async def test_escenario_desconectado_no_publica(publisher, manual_clock):
    inst = DeviceInstance(1, 7, 1, _perfil("desconectado"), publisher, manual_clock, random.Random(1))
    tarea = asyncio.create_task(inst.run())
    await settle()
    await manual_clock.advance(15)
    tarea.cancel()

    assert publisher.en("energy/v1/telemetry/") == []


async def test_tras_una_pausa_no_publica_rafagas_atrasadas(publisher, manual_clock):
    inst = DeviceInstance(1, 7, 1, _perfil(), publisher, manual_clock, random.Random(1))
    tarea = asyncio.create_task(inst.run())
    await settle()
    manual_clock._now += timedelta(seconds=12)  # proceso suspendido
    await manual_clock.advance(0)
    await manual_clock.advance(10)
    tarea.cancel()

    instantes = [datetime.fromisoformat(m["instanteUtc"]) for m in publisher.en("energy/v1/telemetry/")]
    assert instantes == [INICIO + timedelta(seconds=s) for s in (0, 12, 17, 22)]
