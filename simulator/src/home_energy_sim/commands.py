"""Órdenes de encendido y apagado (RF-24, RF-25; XVI-G-4).

El estado encendido/apagado/bloqueado de cada equipo es mutable y vive aparte del perfil, uno por contexto (normal o
cada demostración). Cada contexto aplica solo secuencias más nuevas que la última aplicada y guarda los últimos
``CACHE_ACUSES`` acuses por comandoId: una reentrega recibe el mismo acuse sin repetir la acción. ``SIM_COMANDOS``
permite simular un equipo que no responde (``sin_acuse``) o que falla (``error``) para CP-08.
"""

from collections import OrderedDict
from dataclasses import dataclass
from datetime import datetime

from .contracts import build_command_ack

CACHE_ACUSES = 256
MODOS = ("normal", "sin_acuse", "error")


@dataclass
class EstadoControl:
    estado_confirmado: bool | None
    bloqueado: bool
    secuencia: int = 0

    @property
    def encendido(self) -> bool:
        """Apagado si el último estado confirmado es apagado o el límite lo bloqueó; sin confirmar = encendido."""
        return self.estado_confirmado is not False and not self.bloqueado

    def adoptar(self, estado_confirmado: bool | None, bloqueado: bool, secuencia: int) -> None:
        """Estado que informa el backend: solo si refleja una secuencia igual o más nueva que la aplicada aquí."""
        if secuencia >= self.secuencia:
            self.estado_confirmado, self.bloqueado, self.secuencia = estado_confirmado, bloqueado, secuencia


def secuencia_de(config: dict) -> int:
    valor = config.get("secuenciaAplicada", 0)
    return valor if isinstance(valor, int) and valor >= 0 else 0


def identificable(msg: dict) -> bool:
    return (isinstance(msg.get("comandoId"), str) and isinstance(msg.get("hogarId"), int) and isinstance(msg.get("dispositivoId"), int)
            and isinstance(msg.get("secuencia"), int) and isinstance(msg.get("revision"), int)
            and (msg.get("sesionSimulacionId") is None or isinstance(msg.get("sesionSimulacionId"), str)))


class ProcesadorComandos:
    """Decide y arma el acuse de una orden; no publica. Devuelve None si no se debe responder."""

    def __init__(self, modo: str = "normal") -> None:
        if modo not in MODOS:
            raise ValueError(f"Modo de comandos «{modo}» desconocido")
        self.modo = modo
        self._caches: dict[str, OrderedDict[str, dict]] = {}

    def procesar(self, msg: dict, control: EstadoControl | None, ahora: datetime) -> dict | None:
        if self.modo == "sin_acuse":
            return None
        contexto = msg.get("sesionSimulacionId") or "normal"
        cache = self._caches.setdefault(contexto, OrderedDict())
        if (previo := cache.get(msg["comandoId"])) is not None:
            return previo

        def error(causa: str, estado: bool | None) -> dict:
            return self._acuse(msg, "error", estado, None, ahora, causa)

        # Todo acuse queda en la caché, también los errores: el backend toma el primero como definitivo, así que una
        # reentrega recibe la misma respuesta aunque el contexto aparezca después (sync) o ya haya terminado (stop).
        if control is None:
            ack = error("contexto inexistente: el dispositivo no está en ese contexto", None)
        elif self.modo == "error":
            ack = error("fallo simulado del equipo", control.estado_confirmado)
        elif msg.get("schemaVersion") != 1 or msg.get("accion") not in ("encender", "apagar"):
            ack = error("orden fuera del contrato", control.estado_confirmado)
        elif _fecha(msg.get("expiraUtc")) is None or _fecha(msg["expiraUtc"]) < ahora:
            ack = error("comando vencido", control.estado_confirmado)
        elif msg["secuencia"] <= control.secuencia:
            ack = error(f"secuencia {msg['secuencia']} antigua (aplicada {control.secuencia})", control.estado_confirmado)
        elif msg["accion"] == "encender" and control.bloqueado and msg.get("desbloqueo") is not True:
            # Solo un encendido manual confirmado desbloquea: si el acuse del apagado por límite llegó tarde, el backend
            # aún no sabe del bloqueo y podría haber creado un encendido por horario (RNF-13, H-031).
            ack = error("equipo bloqueado por límite: el encendido requiere confirmar el desbloqueo", control.estado_confirmado)
        else:
            if msg["accion"] == "apagar":
                control.estado_confirmado = False
                if msg.get("origen") == "limite":
                    control.bloqueado = True
            else:
                control.estado_confirmado, control.bloqueado = True, False
            control.secuencia = msg["secuencia"]
            ack = self._acuse(msg, "applied", control.estado_confirmado, ahora, ahora)
        cache[msg["comandoId"]] = ack
        while len(cache) > CACHE_ACUSES:
            cache.popitem(last=False)
        return ack

    @staticmethod
    def _acuse(msg: dict, resultado: str, estado: bool | None, aplicado: datetime | None, ahora: datetime, error: str | None = None) -> dict:
        return build_command_ack(msg["comandoId"], msg["hogarId"], msg["dispositivoId"], msg.get("sesionSimulacionId"), msg["revision"],
                                 msg["secuencia"], resultado, estado, aplicado, error, ahora)


def _fecha(texto) -> datetime | None:
    try:
        return datetime.fromisoformat(str(texto).replace("Z", "+00:00"))
    except ValueError:
        return None
