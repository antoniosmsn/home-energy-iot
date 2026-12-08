"""Estado del simulador (XVI-G-5): energy/v1/simulator/status retenido cada 5 s reales."""

from .clock import Clock
from .contracts import SIMULATOR_STATUS, build_status
from .instance import Publisher
from .manager import SensorManager

INTERVALO_SEGUNDOS = 5


async def publicar_estado(publisher: Publisher, manager: SensorManager, clock: Clock) -> None:
    while True:
        publisher.publish_json(SIMULATOR_STATUS, build_status(manager.instancias_activas, manager.contextos_activos,
                                                              "online", clock.now_utc()), qos=1, retain=True)
        await clock.sleep(INTERVALO_SEGUNDOS)
