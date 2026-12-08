"""Instancia de un sensor virtual: una muestra cada 5 s en grilla fija con la revisión aplicada (RF-08, RF-32)."""

import logging
import random
from datetime import timedelta
from typing import Protocol

from .clock import Clock
from .commands import EstadoControl
from .messages import build_telemetry_message, telemetry_topic
from .profile import Perfil, a_hora_local, potencia

INTERVALO = timedelta(seconds=5)

log = logging.getLogger(__name__)


class Publisher(Protocol):
    def publish_json(self, topic: str, payload: dict, qos: int = 1, retain: bool = False) -> None: ...


class DeviceInstance:
    """Una configuración nueva (``actualizar``) se aplica en el siguiente ciclo; las muestras llevan su revisión."""

    def __init__(self, hogar_id: int, dispositivo_id: int, revision: int, perfil: Perfil, publisher: Publisher,
                 clock: Clock, rng: random.Random, secuencia_aplicada: int = 0) -> None:
        self.hogar_id, self.dispositivo_id = hogar_id, dispositivo_id
        # Estado de control mutable, aparte del perfil: lo cambian las órdenes (RF-24) y la configuración más nueva.
        self.control = EstadoControl(perfil.estado_confirmado, perfil.bloqueado_por_limite, secuencia_aplicada)
        self._aplicada = (revision, perfil)
        self._pendiente: tuple[int, Perfil] | None = None
        self._publisher, self._clock, self._rng = publisher, clock, rng
        self._siguiente = None

    @property
    def revision(self) -> int:
        """Última revisión recibida (aplicada o por aplicar en el siguiente ciclo)."""
        return (self._pendiente or self._aplicada)[0]

    def actualizar(self, revision: int, perfil: Perfil, secuencia_aplicada: int = 0) -> None:
        self._pendiente = (revision, perfil)
        self.control.adoptar(perfil.estado_confirmado, perfil.bloqueado_por_limite, secuencia_aplicada)

    async def run(self) -> None:
        """Publica hasta que se cancela. Tras una pausa larga retoma desde ahora en lugar de publicar en ráfaga."""
        topic = telemetry_topic(self.hogar_id, self.dispositivo_id)
        while True:
            ahora = self._clock.now_utc()
            if self._siguiente is None or ahora - self._siguiente >= INTERVALO:
                self._siguiente = ahora
            instante = self._siguiente
            if self._pendiente is not None:
                self._aplicada, self._pendiente = self._pendiente, None
            revision, perfil = self._aplicada
            w = potencia(perfil, a_hora_local(instante), self.control.encendido, self._rng)
            if w is not None:
                self._publisher.publish_json(
                    topic, build_telemetry_message(self.hogar_id, self.dispositivo_id, w, instante, revision,
                                                   enviado_utc=self._clock.now_utc()), qos=1)
            self._siguiente = instante + INTERVALO
            await self._clock.sleep(max(0.0, (self._siguiente - self._clock.now_utc()).total_seconds()))
