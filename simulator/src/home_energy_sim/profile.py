"""Potencia simulada de un dispositivo (RF-07, RF-08; XVI-G-3).

Fuera de los períodos de uso o con el equipo apagado se publica 0 W; dentro, la potencia base con una variación
uniforme de ±variacionPct (el doble en el escenario «elevado»). El escenario «desconectado» no publica, así el backend
detecta el sensor desconectado (RF-11). La hora local es la de Costa Rica, UTC−6 fijo y sin horario de verano, igual
que en el backend (RNF-10).
"""

import random
import re
from dataclasses import dataclass
from datetime import datetime, timedelta, timezone
from decimal import ROUND_HALF_UP, Decimal

HORA_LOCAL = timezone(timedelta(hours=-6), "America/Costa_Rica")
POTENCIA_MAXIMA_W = Decimal("999999.99")  # máximo del contrato MQTT v1
ESCENARIOS = ("normal", "elevado", "desconectado")
_INTERVALO = re.compile(r"^([0-9]{2}):([0-9]{2})-([0-9]{2}):([0-9]{2})$")


@dataclass(frozen=True)
class Perfil:
    potencia_base_w: Decimal
    variacion_pct: Decimal
    periodos: tuple[tuple[int, int], ...]  # segmentos [inicio, fin) en minutos desde las 00:00
    escenario: str
    estado_confirmado: bool | None
    bloqueado_por_limite: bool
    protegido: bool

    @property
    def encendido(self) -> bool:
        """Apagado solo si el último estado confirmado es apagado o el límite lo bloqueó; sin confirmar = encendido."""
        return self.estado_confirmado is not False and not self.bloqueado_por_limite


def _minutos(h: str, m: str, es_fin: bool) -> int:
    hh, mm = int(h), int(m)
    if mm >= 60 or hh > 24 or (hh == 24 and (not es_fin or mm != 0)):
        raise ValueError(f"Hora inválida {h}:{m}")
    return hh * 60 + mm


def parse_periodos(textos: list[str]) -> tuple[tuple[int, int], ...]:
    """'HH:mm-HH:mm' por período; un período que cruza medianoche se parte en dos segmentos."""
    if not textos:
        raise ValueError("Se requiere al menos un período de uso")
    segmentos: list[tuple[int, int]] = []
    for texto in textos:
        m = _INTERVALO.match(texto)
        if not m:
            raise ValueError(f"Período «{texto}» con formato inválido (HH:mm-HH:mm)")
        inicio, fin = _minutos(m[1], m[2], False), _minutos(m[3], m[4], True)
        if inicio == fin:
            raise ValueError(f"Período «{texto}» vacío")
        if fin > inicio:
            segmentos.append((inicio, fin))
        else:
            segmentos.append((inicio, 1440))
            if fin > 0:
                segmentos.append((0, fin))
    return tuple(sorted(segmentos))


def perfil_desde_config(config: dict) -> Perfil:
    """Perfil a partir del objeto ``config`` del contrato devices/config; ``ValueError`` si no es válido."""
    escenario = config["escenario"]
    if escenario not in ESCENARIOS:
        raise ValueError(f"Escenario «{escenario}» desconocido")
    base, variacion = Decimal(str(config["potenciaBaseW"])), Decimal(str(config["variacionPct"]))
    if not (0 <= base <= POTENCIA_MAXIMA_W and 0 <= variacion <= 100):
        raise ValueError("Potencia base o variación fuera de rango")
    return Perfil(base, variacion, parse_periodos(list(config["periodosUso"])), escenario,
                  config.get("estadoConfirmado"), bool(config["bloqueadoPorLimite"]), bool(config["protegido"]))


def a_hora_local(instante: datetime) -> datetime:
    return instante.astimezone(HORA_LOCAL)


def en_periodo(perfil: Perfil, instante_local: datetime) -> bool:
    minuto = instante_local.hour * 60 + instante_local.minute
    return any(inicio <= minuto < fin for inicio, fin in perfil.periodos)


def potencia(perfil: Perfil, instante_local: datetime, encendido: bool, rng: random.Random) -> Decimal | None:
    """Potencia en W con dos decimales, o ``None`` si el escenario es «desconectado» (no se publica)."""
    if perfil.escenario == "desconectado":
        return None
    if not encendido or not en_periodo(perfil, instante_local):
        return Decimal("0.00")
    v = float(perfil.variacion_pct) / 100
    factor = Decimal(str(1 + rng.uniform(-v, v)))
    base = perfil.potencia_base_w * (2 if perfil.escenario == "elevado" else 1)
    return min(base * factor, POTENCIA_MAXIMA_W).quantize(Decimal("0.01"), rounding=ROUND_HALF_UP).max(Decimal("0.00"))
