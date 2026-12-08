"""Punto de entrada: ``python -m home_energy_sim`` simula el inventario que autoriza el backend hasta Ctrl+C."""

import asyncio
import contextlib
import logging

from .bus import CONECTADO, MqttBus
from .clock import SystemClock
from .config import load_config
from .manager import SensorManager
from .status import publicar_estado

log = logging.getLogger(__name__)


async def _reintentar_sync(manager: SensorManager, clock: SystemClock) -> None:
    while True:
        manager.tick()
        await clock.sleep(1)


async def _run() -> None:
    config = load_config()
    eventos: asyncio.Queue = asyncio.Queue(maxsize=1000)
    bus = MqttBus(config.mqtt_host, config.mqtt_port, config.mqtt_user, config.mqtt_password, config.mqtt_ca_file,
                  asyncio.get_running_loop(), eventos)
    clock = SystemClock()
    manager = SensorManager(bus, clock, modo_comandos=config.sim_comandos)
    bus.start()
    fondo = [asyncio.create_task(publicar_estado(bus, manager, clock)), asyncio.create_task(_reintentar_sync(manager, clock))]
    log.info("Simulador iniciado; esperando el inventario del backend")
    try:
        while True:
            evento = await eventos.get()
            try:
                if evento == CONECTADO:
                    manager.request_sync()
                else:
                    _, topic, payload = evento
                    manager.handle_message(topic, payload)
            except Exception:
                log.exception("Error al procesar un evento MQTT; el simulador sigue")
    finally:
        for t in fondo:
            t.cancel()
        await asyncio.gather(*fondo, return_exceptions=True)
        await manager.close()
        bus.stop()


def main() -> None:
    logging.basicConfig(level=logging.INFO, format="%(asctime)s %(levelname)s %(name)s: %(message)s")
    with contextlib.suppress(KeyboardInterrupt):
        asyncio.run(_run())


if __name__ == "__main__":
    main()
