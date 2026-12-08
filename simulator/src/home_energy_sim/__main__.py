"""Punto de entrada: ``python -m home_energy_sim`` publica muestras del dispositivo demo hasta Ctrl+C."""

import asyncio
import contextlib
import logging

from .clock import SystemClock
from .config import load_config
from .publisher import MqttPublisher
from .skeleton import run_skeleton


async def _run() -> None:
    config = load_config()
    publisher = MqttPublisher(
        config.mqtt_host, config.mqtt_port, config.mqtt_user, config.mqtt_password, config.mqtt_ca_file
    )
    publisher.start()
    stop = asyncio.Event()
    logging.getLogger(__name__).info(
        "Simulando hogar %s, dispositivo %s (%s W ±10 %%) cada 5 s",
        config.hogar_id, config.dispositivo_id, config.potencia_base_w,
    )
    try:
        await run_skeleton(publisher, SystemClock(), config.hogar_id, config.dispositivo_id, config.potencia_base_w, stop)
    finally:
        publisher.stop()


def main() -> None:
    logging.basicConfig(level=logging.INFO, format="%(asctime)s %(levelname)s %(name)s: %(message)s")
    with contextlib.suppress(KeyboardInterrupt):
        asyncio.run(_run())


if __name__ == "__main__":
    main()
