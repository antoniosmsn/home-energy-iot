"""Sesión de demostración acelerada (RF-35, RNF-16; XVI-G-5; hallazgo H-020).

Genera las muestras de 1 a 6 copias de dispositivos en tiempo virtual, con su propio generador aleatorio y el
``sesionSimulacionId`` de la sesión, sin tocar las instancias del modo normal. Cada paso de 5 s virtuales publica sus
muestras y luego un ``tick-ack`` con cuántas publicó. Contrapresión: no avanza más de ``CREDITO_PASOS`` pasos por delante
del último que el backend confirmó (``avance``); mientras espera, cada 2 s reales vuelve a publicar los pasos sin
confirmar con los mismos mensajes (el backend deduplica por mensajeId).
"""

import asyncio
import logging
import random
from datetime import datetime

from .clock import Clock
from .commands import EstadoControl, secuencia_de
from .contracts import SIMULATIONS_TICK_ACK, build_tick_ack
from .instance import Publisher
from .messages import build_telemetry_message, telemetry_topic
from .profile import Perfil, a_hora_local, perfil_desde_config, potencia
from .virtual_clock import VirtualClock

CREDITO_PASOS = 12
REENVIO_SEGUNDOS = 2.0
MAXIMO_DISPOSITIVOS = 6

log = logging.getLogger(__name__)


class DemoSession:
    def __init__(self, sesion_id: str, hogar_id: int, velocidad: int, inicio_virtual: datetime, revision: int,
                 snapshots: list[dict], publisher: Publisher, clock: Clock, rng: random.Random, desde_tick: int = 0) -> None:
        if not 1 <= len(snapshots) <= MAXIMO_DISPOSITIVOS:
            raise ValueError(f"Una demostración lleva de 1 a {MAXIMO_DISPOSITIVOS} dispositivos")
        self.sesion_id, self.hogar_id, self.revision = sesion_id, hogar_id, revision
        self.reloj = VirtualClock(inicio_virtual, velocidad)
        self.dispositivos: dict[int, tuple[int, int, Perfil]] = {
            int(s["dispositivoId"]): (int(s["hogarId"]), int(s["revision"]), perfil_desde_config(s["config"])) for s in snapshots}
        # Estado de control de cada copia: las órdenes de la sesión no tocan el modo normal (RF-35).
        self.controles: dict[int, EstadoControl] = {
            d: EstadoControl(p.estado_confirmado, p.bloqueado_por_limite, secuencia_de(s["config"]))
            for s in snapshots for d, (_, _, p) in [(int(s["dispositivoId"]), self.dispositivos[int(s["dispositivoId"])])]}
        self._publisher, self._clock, self._rng = publisher, clock, rng
        self._tick = desde_tick
        self.tick_confirmado = desde_tick - 1
        self._pendientes: dict[int, list[tuple[str, dict]]] = {}
        self._credito = asyncio.Event()
        self.estado = "activa"

    @property
    def instancias(self) -> int:
        return len(self.dispositivos)

    def confirmar(self, tick: int) -> None:
        """El backend integró las muestras hasta ``tick``: libera crédito y olvida los pasos confirmados."""
        if tick <= self.tick_confirmado:
            return
        self.tick_confirmado = tick
        for t in [t for t in self._pendientes if t <= tick]:
            del self._pendientes[t]
        self._credito.set()

    def quitar_dispositivo(self, dispositivo_id: int) -> None:
        self.dispositivos.pop(dispositivo_id, None)
        self.controles.pop(dispositivo_id, None)

    async def run(self) -> None:
        """Publica pasos hasta que se cancela."""
        while True:
            if self._tick > self.tick_confirmado + CREDITO_PASOS:
                await self._esperar_credito()
                continue
            self.estado = "activa"
            self._publicar_paso(self._tick)
            self._tick += 1
            await self._clock.sleep(self.reloj.espera_real)

    def _publicar_paso(self, tick: int) -> None:
        instante = self.reloj.instante(tick)
        ahora = self._clock.now_utc()
        mensajes: list[tuple[str, dict]] = []
        for dispositivo, (hogar, revision, perfil) in list(self.dispositivos.items()):
            w = potencia(perfil, a_hora_local(instante), self.controles[dispositivo].encendido, self._rng)
            if w is not None:
                mensajes.append((telemetry_topic(hogar, dispositivo),
                                 build_telemetry_message(hogar, dispositivo, w, instante, revision, self.sesion_id, enviado_utc=ahora)))
        mensajes.append((SIMULATIONS_TICK_ACK,
                         build_tick_ack(self.sesion_id, tick, instante, "activa", 0, len(mensajes), enviado_utc=ahora)))
        self._pendientes[tick] = mensajes
        self._publicar(mensajes)

    async def _esperar_credito(self) -> None:
        self.estado = "esperando"
        self._credito.clear()
        inicio = self._clock.now_utc()
        while not self._credito.is_set():
            espera = REENVIO_SEGUNDOS - (self._clock.now_utc() - inicio).total_seconds()
            if espera <= 0:
                for tick in sorted(self._pendientes):
                    self._publicar(self._pendientes[tick])
                inicio = self._clock.now_utc()
                continue
            esperar = asyncio.ensure_future(self._credito.wait())
            dormir = asyncio.ensure_future(self._clock.sleep(espera))
            try:
                await asyncio.wait({esperar, dormir}, return_when=asyncio.FIRST_COMPLETED)
            finally:
                for f in (esperar, dormir):
                    f.cancel()

    def _publicar(self, mensajes: list[tuple[str, dict]]) -> None:
        for topic, payload in mensajes:
            self._publisher.publish_json(topic, payload, qos=1)
