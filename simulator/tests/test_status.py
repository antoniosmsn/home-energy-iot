"""Estado del simulador (XVI-G-5): retenido cada 5 s reales con las instancias activas; offline al detenerse."""

import asyncio
import random

from home_energy_sim.manager import SensorManager
from home_energy_sim.status import publicar_estado

from .conftest import settle
from .test_manager import _config


async def test_status_retenido_cada_5_s_con_las_instancias_activas(publisher, manual_clock):
    manager = SensorManager(publisher, manual_clock, lambda _: random.Random(1))
    manager.apply_config(_config(dispositivo=7))
    tarea = asyncio.create_task(publicar_estado(publisher, manager, manual_clock))
    await settle()
    await manual_clock.advance(5)
    tarea.cancel()
    await manager.close()

    estados = [p for t, p in publisher.retenidos if t == "energy/v1/simulator/status"]
    assert len(estados) == 2
    assert {(e["estado"], e["instanciasActivas"], e["contextosActivos"]) for e in estados} == {("online", 1, 1)}
