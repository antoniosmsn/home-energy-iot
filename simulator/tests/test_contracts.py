"""El simulador produce y entiende exactamente el contrato que usa el backend (contracts/mqtt)."""

import json
import uuid
from datetime import UTC, datetime
from decimal import Decimal
from pathlib import Path

import jsonschema
import pytest
from referencing import Registry, Resource

from home_energy_sim.contracts import (build_ack, build_simulation_ack, build_status, build_sync_request,
                                      build_tick_ack)
from home_energy_sim.messages import build_telemetry_message

CONTRATOS = Path(__file__).resolve().parents[2] / "contracts" / "mqtt"


def _leer(nombre: str) -> dict:
    return json.loads((CONTRATOS / nombre).read_text(encoding="utf-8"))


def _registro() -> Registry:
    recursos = [(p.name, Resource.from_contents(_leer(p.name))) for p in CONTRATOS.glob("*.schema.json")]
    return Registry().with_resources([(r.contents["$id"], r) for _, r in recursos])


def _validar(esquema: str, mensaje: dict, definicion: str | None = None) -> None:
    raiz = _leer(esquema)
    objetivo = {"$ref": f"{raiz['$id']}#/$defs/{definicion}"} if definicion else raiz
    jsonschema.Draft202012Validator(objetivo, registry=_registro(), format_checker=jsonschema.FormatChecker()).validate(
        json.loads(json.dumps(mensaje)))


def test_telemetria_valida_contra_el_esquema():
    _validar("telemetry.v1.schema.json", build_telemetry_message(1, 7, Decimal("482.37"), datetime(2026, 12, 7, 18, tzinfo=UTC), revision=1))


@pytest.mark.parametrize("esquema,ejemplo,definicion", [
    ("telemetry.v1.schema.json", "telemetry.v1.json", None),
    ("devices-config.v1.schema.json", "devices-config.v1.json", None),
    ("devices-ack.v1.schema.json", "devices-ack.v1.json", None),
    ("devices-sync.v1.schema.json", "devices-sync-request.v1.json", "request"),
    ("simulator-status.v1.schema.json", "simulator-status.v1.json", None),
    ("simulations-ack.v1.schema.json", "simulations-ack.v1.json", None),
    ("simulations-tick-ack.v1.schema.json", "simulations-tick-ack.v1.json", None),
])
def test_ejemplos_del_contrato_son_validos(esquema, ejemplo, definicion):
    _validar(esquema, _leer(f"examples/{ejemplo}"), definicion)


def test_acuses_validan_contra_el_esquema():
    op = str(uuid.uuid4())
    _validar("devices-ack.v1.schema.json", build_ack(op, 7, 2, "applied"))
    _validar("devices-ack.v1.schema.json", build_ack(op, 7, 2, "error", "x" * 500))


def test_sync_request_y_status_validan_contra_el_esquema():
    _validar("devices-sync.v1.schema.json", build_sync_request(str(uuid.uuid4())), "request")
    _validar("simulator-status.v1.schema.json", build_status(3, 1, "online"))
    _validar("simulator-status.v1.schema.json", build_status(0, 0, "offline"))


def test_mensajes_de_demostracion_validan_contra_el_esquema():
    sesion = str(uuid.uuid4())
    _validar("simulations-ack.v1.schema.json", build_simulation_ack(str(uuid.uuid4()), sesion, "applied"))
    _validar("simulations-ack.v1.schema.json", build_simulation_ack(str(uuid.uuid4()), sesion, "error", "x" * 500))
    _validar("simulations-tick-ack.v1.schema.json",
             build_tick_ack(sesion, 12, datetime(2026, 12, 7, 6, 1, tzinfo=UTC), "esperando", 0, 2))


def test_acuse_de_comando_valida_contra_el_esquema():
    from home_energy_sim.contracts import build_command_ack
    comando, sesion = str(uuid.uuid4()), str(uuid.uuid4())
    instante = datetime(2026, 12, 7, 18, tzinfo=UTC)
    _validar("devices-command-ack.v1.schema.json", build_command_ack(comando, 1, 7, None, 1, 3, "applied", False, instante))
    _validar("devices-command-ack.v1.schema.json", build_command_ack(comando, 1, 7, sesion, 1, 3, "error", None, None, "x" * 500))


def test_config_con_secuencia_aplicada_es_valida():
    ejemplo = _leer("examples/devices-config.v1.json")
    assert isinstance(ejemplo["config"]["secuenciaAplicada"], int)
    _validar("devices-config.v1.schema.json", ejemplo)
