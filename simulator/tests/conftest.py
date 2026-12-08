from datetime import UTC, datetime

import pytest

from home_energy_sim.clock import FakeClock

INICIO = datetime(2026, 12, 7, 18, 0, 0, tzinfo=UTC)


class RecordingPublisher:
    """Publicador falso: guarda (topic, payload, qos) en lugar de enviarlos al broker."""

    def __init__(self) -> None:
        self.publicados: list[tuple[str, dict, int]] = []

    def publish_json(self, topic: str, payload: dict, qos: int = 1) -> None:
        self.publicados.append((topic, payload, qos))


@pytest.fixture
def publisher() -> RecordingPublisher:
    return RecordingPublisher()


@pytest.fixture
def clock() -> FakeClock:
    return FakeClock(INICIO)
