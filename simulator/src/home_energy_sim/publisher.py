"""Publicador MQTT del simulador: paho-mqtt 2, MQTT 5, TLS contra la CA local y usuario del simulador."""

import json
import logging
import socket
import ssl
import threading
import time
from pathlib import Path

import paho.mqtt.client as mqtt

log = logging.getLogger(__name__)


class MqttPublisher:
    """Conexión con reconexión automática de paho (``loop_start``); QoS 1 encola mientras no hay conexión."""

    def __init__(
        self,
        host: str,
        port: int,
        user: str | None,
        password: str | None,
        ca_file: Path | None,
        use_tls: bool = True,
    ) -> None:
        self._host, self._port = host, port
        self._sin_confirmar: set[int] = set()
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
        self._client.reconnect_delay_set(min_delay=1, max_delay=5)
        self._client.on_connect = self._on_connect
        self._client.on_disconnect = self._on_disconnect
        self._client.on_publish = self._on_publish

    def start(self) -> None:
        self._client.connect_async(self._host, self._port)
        self._client.loop_start()

    def stop(self, timeout: float = 5.0) -> None:
        """Espera (hasta ``timeout`` s) la confirmación de las muestras QoS 1 pendientes antes de desconectar."""
        limite = time.monotonic() + timeout
        while self.pendientes and time.monotonic() < limite:
            time.sleep(0.05)
        if self.pendientes:
            log.warning("%s muestras quedaron sin confirmar al detener el simulador", self.pendientes)
        self._client.disconnect()
        self._client.loop_stop()

    @property
    def pendientes(self) -> int:
        with self._lock:
            return len(self._sin_confirmar)

    def publish_json(self, topic: str, payload: dict, qos: int = 1) -> None:
        """Publica; sin conexión, paho encola el mensaje QoS 1 y lo envía al reconectar."""
        with self._lock:
            info = self._client.publish(topic, json.dumps(payload, separators=(",", ":")), qos=qos)
            if qos > 0:
                self._sin_confirmar.add(info.mid)

    def _on_publish(self, client, userdata, mid, reason_code, properties) -> None:
        with self._lock:
            self._sin_confirmar.discard(mid)

    def _on_connect(self, client, userdata, flags, reason_code, properties) -> None:
        if reason_code.is_failure:
            log.warning("El broker rechazó la conexión: %s", reason_code)
        else:
            log.info("Conectado al broker MQTT %s:%s", self._host, self._port)

    def _on_disconnect(self, client, userdata, flags, reason_code, properties) -> None:
        log.warning("Desconectado del broker (%s); paho reintentará", reason_code)
