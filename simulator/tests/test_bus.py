"""Bus MQTT: publicar no debe bloquearse con el hilo de red de paho (hallazgo de la tarea 7)."""

import asyncio
import threading
from types import SimpleNamespace

import paho.mqtt.client as mqtt

from home_energy_sim.bus import MqttBus


class PahoConPuback:
    """Imita el orden de candados de paho: el PUBACK llega en otro hilo y llama a on_publish con el mutex de salida tomado;
    publish() necesita ese mismo mutex."""

    def __init__(self, bus: MqttBus) -> None:
        self.bus = bus
        self.mutex = threading.Lock()
        self.mid = 0

    def publish(self, topic, payload, qos=0, retain=False):
        self.mid += 1
        mid = self.mid
        tomado = threading.Event()

        def puback() -> None:
            with self.mutex:
                tomado.set()
                self.bus._on_publish(None, None, mid, None, None)

        threading.Thread(target=puback, daemon=True).start()
        tomado.wait(1)
        with self.mutex:
            pass
        return SimpleNamespace(rc=mqtt.MQTT_ERR_SUCCESS, mid=mid)


def test_un_puback_concurrente_no_bloquea_la_publicacion_ni_deja_pendientes():
    bus = MqttBus("localhost", 1883, None, None, None, asyncio.new_event_loop(), asyncio.Queue(), use_tls=False)
    bus._client = PahoConPuback(bus)

    hilo = threading.Thread(target=lambda: [bus.publish_json("t", {"n": i}) for i in range(3)], daemon=True)
    hilo.start()
    hilo.join(2)

    assert not hilo.is_alive(), "publish_json quedó bloqueado esperando al hilo de red de paho"
    assert bus.pendientes == 0
