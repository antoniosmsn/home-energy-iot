"""Bucle mínimo de la fase 0: un dispositivo publica una muestra cada 5 s.

Es el punto de partida del SensorManager del incremento 2, donde este módulo se elimina.
"""

import asyncio
import logging
import random
from datetime import timedelta
from decimal import Decimal
from typing import Protocol

from .clock import Clock
from .messages import build_telemetry_message, telemetry_topic

INTERVALO = timedelta(seconds=5)
VARIACION = 0.10  # RF-07: potencia nominal ±10 %

log = logging.getLogger(__name__)


class Publisher(Protocol):
    def publish_json(self, topic: str, payload: dict, qos: int = 1) -> None: ...


async def run_skeleton(
    publisher: Publisher,
    clock: Clock,
    hogar_id: int,
    dispositivo_id: int,
    potencia_base_w: float,
    stop: asyncio.Event,
    rng: random.Random | None = None,
) -> None:
    """Publica en una grilla fija de 5 s (sin deriva acumulada) hasta que ``stop`` se active."""
    rng = rng or random.Random()
    topic = telemetry_topic(hogar_id, dispositivo_id)
    siguiente = clock.now_utc()
    revision = 0
    while not stop.is_set():
        revision += 1
        potencia = Decimal(str(potencia_base_w * (1 + rng.uniform(-VARIACION, VARIACION))))
        mensaje = build_telemetry_message(
            hogar_id, dispositivo_id, potencia, siguiente, revision, enviado_utc=clock.now_utc()
        )
        publisher.publish_json(topic, mensaje, qos=1)
        log.debug("Publicada %s W en %s", mensaje["potenciaW"], topic)
        siguiente += INTERVALO
        ahora = clock.now_utc()
        if siguiente <= ahora:
            # Pausa (equipo suspendido, proceso detenido): se retoma en el siguiente punto de la grilla
            # en lugar de publicar en ráfaga las muestras atrasadas.
            atraso = (ahora - siguiente) // INTERVALO + 1
            siguiente += INTERVALO * atraso
        await _dormir_o_detener(clock, (siguiente - ahora).total_seconds(), stop)


async def _dormir_o_detener(clock: Clock, segundos: float, stop: asyncio.Event) -> None:
    dormir = asyncio.ensure_future(clock.sleep(segundos))
    detener = asyncio.ensure_future(stop.wait())
    try:
        await asyncio.wait({dormir, detener}, return_when=asyncio.FIRST_COMPLETED)
    finally:
        for tarea in (dormir, detener):
            tarea.cancel()
