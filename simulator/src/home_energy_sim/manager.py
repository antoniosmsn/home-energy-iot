"""Administración dinámica de los sensores virtuales (RF-32, RNF-15; XVI-G-3 y XVI-G-6).

Un diccionario dispositivoId → instancia, con una tarea asyncio por instancia. Cada ``devices/config`` se aplica según
su revisión monotónica: una revisión igual o menor a la conocida se acusa ``ignored`` sin crear otra tarea; una baja
cancela solo esa tarea y deja una marca que impide que un alta obsoleta la reviva. Al conectar o reconectar se pide
la instantánea autorizada (sync/request, reintentada cada 5 s hasta recibir respuesta); mientras tanto las
configuraciones recibidas se encolan y se aplican después de reconciliar, en orden de revisión.
"""

import asyncio
import logging
import random
import uuid
from collections.abc import Callable

from .clock import Clock
from .contracts import DEVICES_ACK, DEVICES_CONFIG, SYNC_REQUEST, SYNC_RESPONSE, build_ack, build_sync_request
from .instance import DeviceInstance, Publisher
from .profile import Perfil, perfil_desde_config

REINTENTO_SYNC_SEGUNDOS = 5
REINICIO_INSTANCIA_SEGUNDOS = 5

log = logging.getLogger(__name__)


def _identificable(msg: dict) -> bool:
    """Un config solo se puede acusar si trae operación, dispositivo y revisión."""
    return (isinstance(msg.get("operacionId"), str) and isinstance(msg.get("dispositivoId"), int)
            and isinstance(msg.get("revision"), int) and msg["revision"] >= 1)


class SensorManager:
    def __init__(self, publisher: Publisher, clock: Clock,
                 rng_factory: Callable[[int], random.Random] = lambda _: random.Random()) -> None:
        self._publisher, self._clock, self._rng_factory = publisher, clock, rng_factory
        self.instances: dict[int, DeviceInstance] = {}
        self._tareas: dict[int, asyncio.Task] = {}
        self._bajas: dict[int, int] = {}
        self._solicitud: str | None = None
        self._solicitudes: set[str] = set()  # todas las de esta sincronización: vale la primera respuesta que llegue
        self._solicitud_enviada = None
        self._cola: list[dict] = []

    @property
    def tareas_activas(self) -> int:
        return sum(1 for t in self._tareas.values() if not t.done())

    @property
    def instancias_activas(self) -> int:
        return len(self.instances)

    @property
    def contextos_activos(self) -> int:
        """Contexto normal (las sesiones de demostración se agregan con la tarea 6)."""
        return 1 if self.instances else 0

    @property
    def sincronizando(self) -> bool:
        return self._solicitud is not None

    # --- entrada MQTT -------------------------------------------------------------------------------------------

    def handle_message(self, topic: str, payload: dict) -> None:
        if topic == DEVICES_CONFIG:
            self.handle_config(payload)
        elif topic == SYNC_RESPONSE:
            self.handle_sync_response(payload)
        else:
            log.warning("Topic inesperado descartado: %s", topic)

    def handle_config(self, msg: dict) -> None:
        if not _identificable(msg):
            log.warning("devices/config sin operación, dispositivo o revisión válidos: descartado")
            return
        if self.sincronizando:
            self._cola.append(msg)
            return
        self._acusar(self.apply_config(msg))

    def apply_config(self, msg: dict) -> dict:
        """Aplica un devices/config y devuelve su acuse (applied | ignored | error) sin publicarlo."""
        op, dispositivo, revision = msg["operacionId"], msg["dispositivoId"], msg["revision"]
        try:
            if msg.get("schemaVersion") != 1:
                raise ValueError(f"schemaVersion {msg.get('schemaVersion')} no soportada")
            match msg.get("accion"):
                case "delete":
                    resultado = self._eliminar(dispositivo, revision)
                case "upsert":
                    resultado = self._upsert(int(msg["hogarId"]), dispositivo, revision, perfil_desde_config(msg["config"]))
                case otra:
                    raise ValueError(f"Acción «{otra}» desconocida")
        except (KeyError, TypeError, ValueError) as ex:
            log.warning("Configuración inválida del dispositivo %s (revisión %s): %s", dispositivo, revision, ex)
            return build_ack(op, dispositivo, revision, "error", str(ex) or type(ex).__name__, self._clock.now_utc())
        return build_ack(op, dispositivo, revision, resultado, enviado_utc=self._clock.now_utc())

    def request_sync(self) -> None:
        self._solicitud = str(uuid.uuid4())
        self._solicitudes.add(self._solicitud)
        self._solicitud_enviada = self._clock.now_utc()
        self._publisher.publish_json(SYNC_REQUEST, build_sync_request(self._solicitud, self._solicitud_enviada), qos=1)
        log.info("Inventario solicitado (%s)", self._solicitud)

    def tick(self) -> None:
        """Reintenta la solicitud de inventario si no hubo respuesta en 5 s (el backend pudo no recibirla)."""
        if self.sincronizando and (self._clock.now_utc() - self._solicitud_enviada).total_seconds() >= REINTENTO_SYNC_SEGUNDOS:
            self.request_sync()

    def handle_sync_response(self, msg: dict) -> None:
        if not self.sincronizando or msg.get("solicitudId") not in self._solicitudes:
            log.info("Respuesta de inventario de otra solicitud ignorada")
            return
        self.reconcile(msg.get("devices") or [])
        self._solicitud = None
        self._solicitudes.clear()
        cola, self._cola = sorted(self._cola, key=lambda m: m["revision"]), []
        for m in cola:
            self._acusar(self.apply_config(m))
        log.info("Inventario reconciliado: %s instancias", len(self.instances))

    def reconcile(self, devices: list[dict]) -> None:
        """Agrega los faltantes, actualiza las revisiones nuevas y detiene los que ya no están en la instantánea."""
        vigentes: dict[int, tuple[int, int, Perfil]] = {}
        for d in devices:
            try:
                vigentes[int(d["dispositivoId"])] = (int(d["hogarId"]), int(d["revision"]), perfil_desde_config(d["config"]))
            except (KeyError, TypeError, ValueError) as ex:
                log.warning("Dispositivo del inventario descartado: %s", ex)
        for dispositivo in [d for d in self.instances if d not in vigentes]:
            self._detener(dispositivo)
        for dispositivo, (hogar, revision, perfil) in vigentes.items():
            inst = self.instances.get(dispositivo)
            if inst is None:
                if self._bajas.get(dispositivo, 0) < revision:
                    self._crear(hogar, dispositivo, revision, perfil)
            elif revision > inst.revision:
                inst.actualizar(revision, perfil)

    async def close(self) -> None:
        tareas = list(self._tareas.values())
        for t in tareas:
            t.cancel()
        await asyncio.gather(*tareas, return_exceptions=True)
        self._tareas.clear()
        self.instances.clear()

    # --- instancias ---------------------------------------------------------------------------------------------

    def _upsert(self, hogar: int, dispositivo: int, revision: int, perfil: Perfil) -> str:
        inst = self.instances.get(dispositivo)
        if inst is not None:
            if inst.revision >= revision:
                return "ignored"
            inst.actualizar(revision, perfil)
            return "applied"
        if self._bajas.get(dispositivo, 0) >= revision:
            return "ignored"  # alta obsoleta de un dispositivo ya dado de baja
        self._crear(hogar, dispositivo, revision, perfil)
        return "applied"

    def _eliminar(self, dispositivo: int, revision: int) -> str:
        inst = self.instances.get(dispositivo)
        if inst is not None and inst.revision >= revision:
            return "ignored"
        self._bajas[dispositivo] = max(self._bajas.get(dispositivo, 0), revision)
        self._detener(dispositivo)
        return "applied"

    def _crear(self, hogar: int, dispositivo: int, revision: int, perfil: Perfil) -> None:
        inst = DeviceInstance(hogar, dispositivo, revision, perfil, self._publisher, self._clock, self._rng_factory(dispositivo))
        self.instances[dispositivo] = inst
        self._tareas[dispositivo] = asyncio.create_task(self._supervisar(inst), name=f"sensor-{dispositivo}")

    def _detener(self, dispositivo: int) -> None:
        self.instances.pop(dispositivo, None)
        tarea = self._tareas.pop(dispositivo, None)
        if tarea is not None:
            tarea.cancel()

    async def _supervisar(self, inst: DeviceInstance) -> None:
        """Una excepción de una instancia se registra y reinicia solo esa instancia."""
        while True:
            try:
                await inst.run()
                return
            except asyncio.CancelledError:
                raise
            except Exception:
                log.exception("La instancia del dispositivo %s falló; se reinicia en %s s", inst.dispositivo_id,
                              REINICIO_INSTANCIA_SEGUNDOS)
                await self._clock.sleep(REINICIO_INSTANCIA_SEGUNDOS)

    def _acusar(self, ack: dict) -> None:
        self._publisher.publish_json(DEVICES_ACK, ack, qos=1)
