"""Bucle del esqueleto: una muestra cada 5 s (RF-08) con potencia base ±10 % (RF-07)."""

import asyncio
import random
from datetime import datetime, timedelta

from home_energy_sim.skeleton import run_skeleton

from .conftest import INICIO


def _detener_al_llegar(clock, stop: asyncio.Event, limite: timedelta) -> None:
    clock.on_advance = lambda ahora: stop.set() if ahora >= INICIO + limite else None


async def test_skeleton_publica_cada_5s_con_reloj_falso(publisher, clock):
    stop = asyncio.Event()
    _detener_al_llegar(clock, stop, timedelta(seconds=15))

    await asyncio.wait_for(run_skeleton(publisher, clock, 1, 7, 1000, stop), timeout=5)

    assert len(publisher.publicados) == 3
    assert {t for t, _, _ in publisher.publicados} == {"energy/v1/telemetry/1/7"}
    assert {q for _, _, q in publisher.publicados} == {1}
    instantes = [datetime.fromisoformat(p["instanteUtc"]) for _, p, _ in publisher.publicados]
    assert [b - a for a, b in zip(instantes, instantes[1:])] == [timedelta(seconds=5)] * 2
    assert instantes[0] == INICIO
    assert [p["revision"] for _, p, _ in publisher.publicados] == [1, 2, 3]


async def test_skeleton_potencia_dentro_de_mas_menos_10_por_ciento(publisher, clock):
    stop = asyncio.Event()
    _detener_al_llegar(clock, stop, timedelta(minutes=10))

    await asyncio.wait_for(run_skeleton(publisher, clock, 1, 7, 1000, stop, rng=random.Random(42)), timeout=5)

    potencias = [p["potenciaW"] for _, p, _ in publisher.publicados]
    assert len(potencias) == 120
    assert all(900 <= w <= 1100 for w in potencias)
    assert len(set(potencias)) > 1


async def test_skeleton_se_detiene_sin_publicar_si_stop_ya_esta_activo(publisher, clock):
    stop = asyncio.Event()
    stop.set()

    await asyncio.wait_for(run_skeleton(publisher, clock, 1, 7, 1000, stop), timeout=5)

    assert publisher.publicados == []


async def test_skeleton_tras_una_pausa_no_publica_rafagas_atrasadas(clock):
    """Si el proceso se detiene 12 s, retoma en el siguiente punto de la grilla en lugar de ponerse al día."""

    class PublicadorLento:
        def __init__(self) -> None:
            self.instantes: list[datetime] = []

        def publish_json(self, topic, payload, qos=1):
            self.instantes.append(datetime.fromisoformat(payload["instanteUtc"]))
            if len(self.instantes) == 1:
                clock._now += timedelta(seconds=12)  # pausa (p. ej. equipo suspendido)

    publicador = PublicadorLento()
    stop = asyncio.Event()
    _detener_al_llegar(clock, stop, timedelta(seconds=25))

    await asyncio.wait_for(run_skeleton(publicador, clock, 1, 7, 1000, stop), timeout=5)

    assert publicador.instantes == [INICIO + timedelta(seconds=s) for s in (0, 15, 20)]


async def test_cancelar_skeleton_no_deja_tareas_pendientes(publisher):
    from home_energy_sim.clock import SystemClock

    stop = asyncio.Event()
    tarea = asyncio.create_task(run_skeleton(publisher, SystemClock(), 1, 7, 1000, stop))
    await asyncio.sleep(0.05)
    antes = asyncio.all_tasks() - {tarea, asyncio.current_task()}

    tarea.cancel()
    with __import__("pytest").raises(asyncio.CancelledError):
        await tarea
    await asyncio.sleep(0)

    assert antes, "la espera debía crear tareas internas"
    assert all(t.done() for t in antes)
