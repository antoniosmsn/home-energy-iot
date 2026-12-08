"""Conexión MQTT compartida del simulador (XVI-G-6): paho-mqtt 2, MQTT 5, TLS contra la CA local.

Publica telemetría, acuses, solicitudes de inventario y estado; recibe devices/config y sync/response. paho corre en
su propio hilo (``loop_start``) y entrega cada evento al bucle asyncio por una cola segura
(``call_soon_threadsafe``); los cambios se aplican así en un solo hilo. El LWT deja el estado retenido en offline.
"""

import asyncio
import json
import logging
import socket
import ssl
import threading
import time
from pathlib import Path

import paho.mqtt.client as mqtt

from .contracts import SIMULATOR_STATUS, SUSCRIPCIONES, build_status

log = logging.getLogger(__name__)

CONECTADO = ("conectado",)
MAX_EN_COLA = 1000  # publicaciones QoS 1 retenidas por paho sin conexión; las más nuevas se descartan después


class MqttBus:
    """Reconexión automática de paho; QoS 1 encola mientras no hay conexión. Eventos: CONECTADO y ("mensaje", topic, dict)."""

    def __init__(
        self,
        host: str,
        port: int,
        user: str | None,
        password: str | None,
        ca_file: Path | None,
        loop: asyncio.AbstractEventLoop,
        eventos: asyncio.Queue,
        use_tls: bool = True,
    ) -> None:
        self._host, self._port = host, port
        self._loop, self._eventos = loop, eventos
        self._sin_confirmar: set[int] = set()
        # Confirmaciones que llegaron antes de registrar su mid (el PUBACK puede ganarle a publish_json).
        self._confirmados_antes: set[int] = set()
        self._lock = threading.Lock()
        self._client = mqtt.Client(
            mqtt.CallbackAPIVersion.VERSION2,
            client_id=f"simulator-{socket.gethostname().lower()}",
            protocol=mqtt.MQTTv5,
        )
        if user:
            self._client.username_pw_set(user, password)
        if use_tls:
            if ca_file is None or not ca_file.is_file():
                raise FileNotFoundError(
                    f"No se encontró la CA '{ca_file}'. Genere los certificados con infrastructure/certs/generate-dev-certs.sh."
                )
            self._client.tls_set(ca_certs=str(ca_file), tls_version=ssl.PROTOCOL_TLS_CLIENT)
        self._client.will_set(SIMULATOR_STATUS, json.dumps(build_status(0, 0, "offline")), qos=1, retain=True)
        self._client.reconnect_delay_set(min_delay=1, max_delay=5)
        self._client.max_queued_messages_set(MAX_EN_COLA)
        self._client.on_connect = self._on_connect
        self._client.on_disconnect = self._on_disconnect
        self._client.on_publish = self._on_publish
        self._client.on_message = self._on_message

    def start(self) -> None:
        self._client.connect_async(self._host, self._port)
        self._client.loop_start()

    def stop(self, timeout: float = 5.0) -> None:
        """Publica offline, espera (hasta ``timeout`` s) las confirmaciones QoS 1 pendientes y desconecta."""
        if self._client.is_connected():
            self.publish_json(SIMULATOR_STATUS, build_status(0, 0, "offline"), qos=1, retain=True)
        limite = time.monotonic() + timeout
        while self.pendientes and time.monotonic() < limite:
            time.sleep(0.05)
        if self.pendientes:
            log.warning("%s mensajes quedaron sin confirmar al detener el simulador", self.pendientes)
        self._client.disconnect()
        self._client.loop_stop()

    @property
    def pendientes(self) -> int:
        with self._lock:
            return len(self._sin_confirmar)

    def publish_json(self, topic: str, payload: dict, qos: int = 1, retain: bool = False) -> None:
        """Publica; sin conexión, paho encola el mensaje QoS 1 y lo envía al reconectar."""
        # paho llama a on_publish con su mutex de salida tomado y publish() necesita ese mutex: llamar a publish() con
        # self._lock tomado interbloquea ambos hilos cuando la ventana de mensajes en vuelo se llena.
        info = self._client.publish(topic, json.dumps(payload, separators=(",", ":")), qos=qos, retain=retain)
        if info.rc != mqtt.MQTT_ERR_SUCCESS and info.rc != mqtt.MQTT_ERR_NO_CONN:
            log.warning("No se pudo encolar la publicación en %s (%s)", topic, mqtt.error_string(info.rc))
            return
        with self._lock:
            if info.mid in self._confirmados_antes:
                self._confirmados_antes.discard(info.mid)
            elif qos > 0:
                self._sin_confirmar.add(info.mid)

    def _entregar(self, evento: tuple) -> None:
        def poner() -> None:
            if evento == CONECTADO and self._eventos.full():
                # El aviso de conexión no se pierde: desencadena la sincronización completa, que repone lo descartado.
                self._eventos.get_nowait()
            try:
                self._eventos.put_nowait(evento)
            except asyncio.QueueFull:
                log.warning("Cola de eventos llena: se descarta %s", evento[:2])
        self._loop.call_soon_threadsafe(poner)

    def _on_publish(self, client, userdata, mid, reason_code, properties) -> None:
        with self._lock:
            if mid in self._sin_confirmar:
                self._sin_confirmar.discard(mid)
            else:
                self._confirmados_antes.add(mid)

    def _on_connect(self, client, userdata, flags, reason_code, properties) -> None:
        if reason_code.is_failure:
            log.warning("El broker rechazó la conexión: %s", reason_code)
            return
        log.info("Conectado al broker MQTT %s:%s", self._host, self._port)
        # Sesión limpia: cada conexión vuelve a suscribirse y pide el inventario completo.
        client.subscribe([(t, 1) for t in SUSCRIPCIONES])
        self._entregar(CONECTADO)

    def _on_disconnect(self, client, userdata, flags, reason_code, properties) -> None:
        log.warning("Desconectado del broker (%s); paho reintentará", reason_code)

    def _on_message(self, client, userdata, message) -> None:
        try:
            payload = json.loads(message.payload)
        except (ValueError, UnicodeDecodeError) as ex:
            log.warning("Mensaje inválido en %s descartado: %s", message.topic, ex)
            return
        if not isinstance(payload, dict):
            log.warning("Mensaje en %s no es un objeto JSON: descartado", message.topic)
            return
        self._entregar(("mensaje", message.topic, payload))
