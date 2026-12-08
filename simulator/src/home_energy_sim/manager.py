"""Administración dinámica de los sensores virtuales (RF-32, RNF-15; XVI-G-3 y XVI-G-6).

Un diccionario dispositivoId → instancia, con una tarea asyncio por instancia. Cada ``devices/config`` se aplica según
su revisión monotónica: una revisión igual o menor a la conocida se acusa ``ignored`` sin crear otra tarea; una baja
cancela solo esa tarea y deja una marca que impide que un alta obsoleta la reviva. Al conectar o reconectar se pide
la instantánea autorizada (sync/request, reintentada cada 5 s hasta recibir respuesta); mientras tanto las
configuraciones recibidas se encolan y se aplican después de reconciliar, en orden de revisión.

Las demostraciones (``simulations/config``, RF-35) corren como tareas aparte, una por sesión: ``start`` la crea,
``stop`` la cancela y ``avance`` le da crédito. La instantánea trae las sesiones vigentes: se reanudan desde el paso
siguiente al último confirmado y se detienen las que ya no figuran; un start o stop recibido mientras se espera la
instantánea se aplica después de reconciliar, porque la instantánea pudo tomarse antes que él.
"""

import asyncio
import logging
import random
import uuid
from collections.abc import Callable

from .clock import Clock
from .commands import ProcesadorComandos, identificable, secuencia_de
from datetime import datetime

from .contracts import (COMMAND_PREFIX, DEVICES_ACK, DEVICES_CONFIG, SIMULATIONS_ACK, SIMULATIONS_CONFIG, SYNC_REQUEST, SYNC_RESPONSE,
                        build_ack, build_simulation_ack, build_sync_request, command_ack_topic)
from .demo import DemoSession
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
                 rng_factory: Callable[[int], random.Random] = lambda _: random.Random(), modo_comandos: str = "normal") -> None:
        self._publisher, self._clock, self._rng_factory = publisher, clock, rng_factory
        self._comandos = ProcesadorComandos(modo_comandos)
        self.instances: dict[int, DeviceInstance] = {}
        self._tareas: dict[int, asyncio.Task] = {}
        self._bajas: dict[int, int] = {}
        self._solicitud: str | None = None
        self._solicitudes: set[str] = set()  # todas las de esta sincronización: vale la primera respuesta que llegue
        self._solicitud_enviada = None
        self._cola: list[dict] = []
        self.demos: dict[str, DemoSession] = {}
        self._cola_demos: list[dict] = []  # start/stop recibidos durante la sync: se aplican después de reconciliar
        self._tareas_demo: dict[str, asyncio.Task] = {}
        # Sesiones detenidas: un start reentregado (QoS 1) después del stop no las vuelve a crear.
        self._demos_cerradas: set[str] = set()

    @property
    def tareas_activas(self) -> int:
        return sum(1 for t in self._tareas.values() if not t.done())

    @property
    def instancias_activas(self) -> int:
        """Instancias del modo normal más las copias de las demostraciones."""
        return len(self.instances) + sum(d.instancias for d in self.demos.values())

    @property
    def contextos_activos(self) -> int:
        """Contexto normal (si tiene instancias) más una por demostración."""
        return (1 if self.instances else 0) + len(self.demos)

    @property
    def sincronizando(self) -> bool:
        return self._solicitud is not None

    # --- entrada MQTT -------------------------------------------------------------------------------------------

    def handle_message(self, topic: str, payload: dict) -> None:
        if topic == DEVICES_CONFIG:
            self.handle_config(payload)
        elif topic == SYNC_RESPONSE:
            self.handle_sync_response(payload)
        elif topic == SIMULATIONS_CONFIG:
            self.handle_simulation(payload)
        elif topic.startswith(COMMAND_PREFIX):
            self.handle_command(payload)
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

    def handle_command(self, msg: dict) -> None:
        """Orden de encendido o apagado (XVI-G-4): aplica y acusa en el contexto indicado."""
        if not identificable(msg):
            log.warning("Orden sin comando, hogar, dispositivo, revisión o secuencia válidos: descartada")
            return
        sesion, dispositivo = msg.get("sesionSimulacionId"), msg["dispositivoId"]
        if sesion is None:
            inst = self.instances.get(dispositivo)
            control = inst.control if inst is not None and inst.hogar_id == msg["hogarId"] else None
        else:
            demo = self.demos.get(sesion)
            control = demo.controles.get(dispositivo) if demo is not None and demo.hogar_id == msg["hogarId"] else None
        ack = self._comandos.procesar(msg, control, self._clock.now_utc())
        if ack is not None:
            log.info("Orden %s %s del dispositivo %s: %s", msg["comandoId"], msg.get("accion"), dispositivo, ack["resultado"])
            self._publisher.publish_json(command_ack_topic(msg["hogarId"], dispositivo), ack, qos=1)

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
                    resultado = self._upsert(int(msg["hogarId"]), dispositivo, revision, perfil_desde_config(msg["config"]),
                                             secuencia_de(msg["config"]))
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
        self.reconcile_demos(msg.get("activeSimulations") or [])
        self._solicitud = None
        self._solicitudes.clear()
        cola, self._cola = sorted(self._cola, key=lambda m: m["revision"]), []
        for m in cola:
            self._acusar(self.apply_config(m))
        demos, self._cola_demos = self._cola_demos, []
        for m in demos:
            self.handle_simulation(m)
        log.info("Inventario reconciliado: %s instancias", len(self.instances))

    def reconcile(self, devices: list[dict]) -> None:
        """Agrega los faltantes, actualiza las revisiones nuevas y detiene los que ya no están en la instantánea."""
        vigentes: dict[int, tuple[int, int, Perfil, int]] = {}
        for d in devices:
            try:
                vigentes[int(d["dispositivoId"])] = (int(d["hogarId"]), int(d["revision"]), perfil_desde_config(d["config"]),
                                                     secuencia_de(d["config"]))
            except (KeyError, TypeError, ValueError) as ex:
                log.warning("Dispositivo del inventario descartado: %s", ex)
        for dispositivo in [d for d in self.instances if d not in vigentes]:
            # Se recuerda como baja: una configuración vieja reentregada después de la sync no lo revive.
            self._bajas[dispositivo] = max(self._bajas.get(dispositivo, 0), self.instances[dispositivo].revision)
            self._detener(dispositivo)
        for dispositivo, (hogar, revision, perfil, secuencia) in vigentes.items():
            inst = self.instances.get(dispositivo)
            if inst is None:
                if self._bajas.get(dispositivo, 0) < revision:
                    self._crear(hogar, dispositivo, revision, perfil, secuencia)
            elif revision > inst.revision:
                inst.actualizar(revision, perfil, secuencia)
            else:
                # Misma revisión: el estado confirmado pudo cambiar con un acuse que no llegó a esta instancia.
                inst.control.adoptar(perfil.estado_confirmado, perfil.bloqueado_por_limite, secuencia)

    # --- demostraciones ------------------------------------------------------------------------------------------

    def handle_simulation(self, msg: dict) -> None:
        sesion, op = msg.get("sesionSimulacionId"), msg.get("operacionId")
        if not isinstance(sesion, str) or not isinstance(op, str):
            log.warning("simulations/config sin sesión u operación: descartado")
            return
        accion = msg.get("accion")
        if self.sincronizando and accion in ("start", "stop"):
            self._cola_demos.append(msg)
            return
        if accion == "avance":
            demo = self.demos.get(sesion)
            if demo is not None and isinstance(msg.get("tickConfirmado"), int):
                demo.confirmar(msg["tickConfirmado"])
            return
        try:
            if msg.get("schemaVersion") != 1:
                raise ValueError(f"schemaVersion {msg.get('schemaVersion')} no soportada")
            match accion:
                case "start":
                    nueva = sesion not in self.demos and sesion not in self._demos_cerradas
                    resultado = self._iniciar_demo(msg, desde_tick=0) if nueva else "ignored"
                case "stop":
                    resultado = "applied" if self._detener_demo(sesion) else "ignored"
                case otra:
                    raise ValueError(f"Acción «{otra}» desconocida")
        except (KeyError, TypeError, ValueError) as ex:
            log.warning("Orden de demostración inválida (%s): %s", sesion, ex)
            self._publisher.publish_json(SIMULATIONS_ACK, build_simulation_ack(op, sesion, "error", str(ex) or type(ex).__name__,
                                                                               self._clock.now_utc()), qos=1)
            return
        self._publisher.publish_json(SIMULATIONS_ACK, build_simulation_ack(op, sesion, resultado, enviado_utc=self._clock.now_utc()), qos=1)

    def reconcile_demos(self, sesiones: list[dict]) -> None:
        """Detiene las demostraciones que ya no están vigentes y reanuda las que falten desde tickConfirmado + 1."""
        vigentes = {s.get("sesionSimulacionId"): s for s in sesiones if isinstance(s, dict)}
        for sesion in [s for s in self.demos if s not in vigentes]:
            self._detener_demo(sesion)
        for sesion, s in vigentes.items():
            if sesion in self.demos:
                if isinstance(s.get("tickConfirmado"), int):
                    self.demos[sesion].confirmar(s["tickConfirmado"])
                continue
            self._demos_cerradas.discard(sesion)  # el inventario del backend manda
            try:
                tick = s.get("tickConfirmado")
                self._iniciar_demo(s, desde_tick=(tick + 1) if isinstance(tick, int) else 0)
            except (KeyError, TypeError, ValueError) as ex:
                log.warning("Demostración del inventario descartada (%s): %s", sesion, ex)

    def _iniciar_demo(self, msg: dict, desde_tick: int) -> str:
        sesion = msg["sesionSimulacionId"]
        inicio = datetime.fromisoformat(str(msg["inicioVirtualUtc"]).replace("Z", "+00:00"))
        demo = DemoSession(sesion, int(msg["hogarId"]), int(msg["velocidad"]), inicio, int(msg["revision"]), list(msg["deviceSnapshots"]),
                           self._publisher, self._clock, self._rng_factory(hash(sesion)), desde_tick=desde_tick)
        self.demos[sesion] = demo
        self._tareas_demo[sesion] = asyncio.create_task(self._supervisar_demo(demo), name=f"demo-{sesion}")
        log.info("Demostración %s iniciada a %s× desde el paso %s", sesion, demo.reloj.velocidad, desde_tick)
        return "applied"

    def _detener_demo(self, sesion: str) -> bool:
        demo = self.demos.pop(sesion, None)
        self._demos_cerradas.add(sesion)  # también si el stop llegó antes que su start
        tarea = self._tareas_demo.pop(sesion, None)
        if tarea is not None:
            tarea.cancel()
        return demo is not None

    async def _supervisar_demo(self, demo: DemoSession) -> None:
        """Una excepción reinicia la sesión desde el paso siguiente al último confirmado."""
        while True:
            try:
                await demo.run()
                return
            except asyncio.CancelledError:
                raise
            except Exception:
                log.exception("La demostración %s falló; se reanuda en %s s", demo.sesion_id, REINICIO_INSTANCIA_SEGUNDOS)
                await self._clock.sleep(REINICIO_INSTANCIA_SEGUNDOS)

    async def close(self) -> None:
        for sesion in list(self.demos):
            tarea = self._tareas_demo.get(sesion)
            self._detener_demo(sesion)
            if tarea is not None:
                await asyncio.gather(tarea, return_exceptions=True)
        tareas = list(self._tareas.values())
        for t in tareas:
            t.cancel()
        await asyncio.gather(*tareas, return_exceptions=True)
        self._tareas.clear()
        self.instances.clear()

    # --- instancias ---------------------------------------------------------------------------------------------

    def _upsert(self, hogar: int, dispositivo: int, revision: int, perfil: Perfil, secuencia: int = 0) -> str:
        inst = self.instances.get(dispositivo)
        if inst is not None:
            if inst.revision >= revision:
                # Revisión conocida, pero el estado confirmado se adopta si refleja una secuencia igual o más nueva.
                inst.control.adoptar(perfil.estado_confirmado, perfil.bloqueado_por_limite, secuencia)
                return "ignored"
            inst.actualizar(revision, perfil, secuencia)
            return "applied"
        if self._bajas.get(dispositivo, 0) >= revision:
            return "ignored"  # alta obsoleta de un dispositivo ya dado de baja
        self._crear(hogar, dispositivo, revision, perfil, secuencia)
        return "applied"

    def _eliminar(self, dispositivo: int, revision: int) -> str:
        inst = self.instances.get(dispositivo)
        if inst is not None and inst.revision >= revision:
            return "ignored"
        self._bajas[dispositivo] = max(self._bajas.get(dispositivo, 0), revision)
        self._detener(dispositivo)
        for demo in self.demos.values():
            demo.quitar_dispositivo(dispositivo)
        return "applied"

    def _crear(self, hogar: int, dispositivo: int, revision: int, perfil: Perfil, secuencia: int = 0) -> None:
        inst = DeviceInstance(hogar, dispositivo, revision, perfil, self._publisher, self._clock, self._rng_factory(dispositivo), secuencia)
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
