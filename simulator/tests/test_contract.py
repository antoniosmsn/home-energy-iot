"""El simulador produce exactamente el contrato que valida el backend (contracts/mqtt)."""

import json
from datetime import UTC, datetime
from decimal import Decimal
from pathlib import Path

import jsonschema
import jsonschema.protocols

from home_energy_sim.messages import build_telemetry_message

CONTRATOS = Path(__file__).resolve().parents[2] / "contracts" / "mqtt"


def _validador() -> "jsonschema.protocols.Validator":
    esquema = json.loads((CONTRATOS / "telemetry.v1.schema.json").read_text(encoding="utf-8"))
    return jsonschema.Draft202012Validator(esquema, format_checker=jsonschema.FormatChecker())


def test_mensaje_valida_contra_contracts_mqtt_telemetry_v1_schema():
    m = build_telemetry_message(1, 7, Decimal("482.37"), datetime(2026, 12, 7, 18, tzinfo=UTC), revision=1)

    _validador().validate(json.loads(json.dumps(m)))


def test_ejemplo_del_contrato_es_valido():
    _validador().validate(json.loads((CONTRATOS / "examples" / "telemetry.v1.json").read_text(encoding="utf-8")))
