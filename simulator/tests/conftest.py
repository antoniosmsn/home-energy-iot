import asyncio
from datetime import UTC, datetime, timedelta

import pytest

from home_energy_sim.clock import FakeClock

INICIO = datetime(2026, 12, 7, 18, 0, 0, tzinfo=UTC)


class RecordingPublisher:
    """Publicador falso: guarda (topic, payload, qos) en lugar de enviarlos al broker."""

    def __init__(self) -> None:
        self.publicados: list[tuple[str, dict, int]] = []
        self.retenidos: list[tuple[str, dict]] = []
        self.fallar: set[int] = set()

    def publish_json(self, topic: str, payload: dict, qos: int = 1, retain: bool = False) -> None:
        if payload.get("dispositivoId") in self.fallar and topic.startswith("energy/v1/telemetry/"):
            self.fallar.discard(payload["dispositivoId"])
            raise RuntimeError("fallo de publicación simulado")
        self.publicados.append((topic, payload, qos))
        if retain:
            self.retenidos.append((topic, payload))

    def en(self, prefijo: str) -> list[dict]:
        return [p for t, p, _ in self.publicados if t.startswith(prefijo)]


class ManualClock:
    """Reloj que solo avanza cuando la prueba llama a ``advance``; despierta en orden a quien duerme."""

    def __init__(self, start: datetime) -> None:
        self._now = start
        self._esperas: list[tuple[datetime, asyncio.Future]] = []

    def now_utc(self) -> datetime:
        return self._now

    async def sleep(self, seconds: float) -> None:
        fut = asyncio.get_running_loop().create_future()
        self._esperas.append((self._now + timedelta(seconds=seconds), fut))
        await fut

    async def advance(self, seconds: float) -> None:
        fin = self._now + timedelta(seconds=seconds)
        while True:
            vencidas = [w for w in self._esperas if w[0] <= fin and not w[1].done()]
            if not vencidas:
                break
            self._now = max(self._now, min(w[0] for w in vencidas))
            for cuando, fut in self._esperas:
                if cuando <= self._now and not fut.done():
                    fut.set_result(None)
            self._esperas = [w for w in self._esperas if not w[1].done()]
            await settle()
        self._now = fin
        await settle()


async def settle() -> None:
    for _ in range(20):
        await asyncio.sleep(0)


@pytest.fixture
def publisher() -> RecordingPublisher:
    return RecordingPublisher()


@pytest.fixture
def clock() -> FakeClock:
    return FakeClock(INICIO)


@pytest.fixture
def manual_clock() -> ManualClock:
    return ManualClock(INICIO)
