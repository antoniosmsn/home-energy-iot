"""Reloj inyectable: el sistema real en ejecución y uno falso, controlado, en las pruebas."""

import asyncio
from collections.abc import Callable
from datetime import UTC, datetime, timedelta
from typing import Protocol


class Clock(Protocol):
    def now_utc(self) -> datetime: ...

    async def sleep(self, seconds: float) -> None: ...


class SystemClock:
    def now_utc(self) -> datetime:
        return datetime.now(UTC)

    async def sleep(self, seconds: float) -> None:
        await asyncio.sleep(seconds)


class FakeClock:
    """Avanza el tiempo al instante cuando se duerme; ``on_advance`` se llama con la nueva hora."""

    def __init__(self, start: datetime) -> None:
        self._now = start
        self.on_advance: Callable[[datetime], None] | None = None

    def now_utc(self) -> datetime:
        return self._now

    async def sleep(self, seconds: float) -> None:
        self._now += timedelta(seconds=seconds)
        if self.on_advance is not None:
            self.on_advance(self._now)
        await asyncio.sleep(0)
