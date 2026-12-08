"""Tiempo virtual de una demostración (RF-35, RNF-16): pasos de 5 s virtuales desde el inicio indicado.

A velocidad ``v`` un paso dura 5 / v segundos reales (1×, 60×, 360× o 1440×). El instante de cada paso se calcula
desde el inicio y no por acumulación, así que el tiempo virtual no deriva aunque el ritmo real varíe.
"""

from datetime import datetime, timedelta

PASO_VIRTUAL = timedelta(seconds=5)
VELOCIDADES = (1, 60, 360, 1440)


class VirtualClock:
    def __init__(self, inicio_virtual: datetime, velocidad: int) -> None:
        if velocidad not in VELOCIDADES:
            raise ValueError(f"Velocidad {velocidad} no soportada")
        if inicio_virtual.tzinfo is None:
            raise ValueError("El inicio virtual debe tener zona horaria")
        self.inicio_virtual, self.velocidad = inicio_virtual, velocidad

    def instante(self, tick: int) -> datetime:
        return self.inicio_virtual + PASO_VIRTUAL * tick

    @property
    def espera_real(self) -> float:
        """Segundos reales entre dos pasos."""
        return PASO_VIRTUAL.total_seconds() / self.velocidad
