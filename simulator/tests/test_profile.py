"""Potencia simulada de un dispositivo (RF-07, RF-08): período de uso, variación, escenario y apagado."""

import random
from datetime import UTC, datetime
from decimal import Decimal

import pytest

from home_energy_sim.profile import Perfil, a_hora_local, en_periodo, parse_periodos, potencia


def _perfil(escenario: str = "normal", periodos=("18:00-22:00",), base="1000", variacion="10") -> Perfil:
    return Perfil(Decimal(base), Decimal(variacion), parse_periodos(list(periodos)), escenario, None, False, False)


def _local(h: int, m: int = 0) -> datetime:
    return a_hora_local(datetime(2026, 12, 8, h + 6, m, tzinfo=UTC)) if h < 18 else a_hora_local(datetime(2026, 12, 9, h - 18, m, tzinfo=UTC))


def test_rangos_normal_elevado_y_cero_fuera_de_periodo():
    rng = random.Random(7)
    normal = [potencia(_perfil(), _local(19), True, rng) for _ in range(300)]
    elevado = [potencia(_perfil("elevado"), _local(19), True, rng) for _ in range(300)]

    assert all(Decimal("900") <= w <= Decimal("1100") for w in normal)
    assert all(Decimal("1800") <= w <= Decimal("2200") for w in elevado)
    assert len(set(normal)) > 1
    assert potencia(_perfil(), _local(10), True, rng) == Decimal("0.00")
    assert all(w == w.quantize(Decimal("0.01")) for w in normal + elevado)


def test_apagado_publica_cero():
    assert potencia(_perfil(), _local(19), False, random.Random(1)) == Decimal("0.00")
    assert potencia(_perfil("elevado"), _local(19), False, random.Random(1)) == Decimal("0.00")


def test_desconectado_no_publica():
    assert potencia(_perfil("desconectado"), _local(19), True, random.Random(1)) is None


def test_periodo_que_cruza_medianoche_y_dia_completo():
    cruza = _perfil(periodos=("22:00-02:00",))
    completo = _perfil(periodos=("00:00-24:00",))

    assert [en_periodo(cruza, _local(h)) for h in (21, 22, 23, 1, 2)] == [False, True, True, True, False]
    assert all(en_periodo(completo, _local(h)) for h in (0, 12, 23))


def test_hora_local_de_costa_rica_es_utc_menos_6():
    assert a_hora_local(datetime(2026, 12, 8, 3, 30, tzinfo=UTC)).strftime("%H:%M") == "21:30"


def test_potencia_nunca_supera_el_maximo_del_contrato():
    assert potencia(_perfil("elevado", base="999999.99"), _local(19), True, random.Random(3)) <= Decimal("999999.99")


@pytest.mark.parametrize("texto", ["25:00-26:00", "08:00", "10:00-10:00"])
def test_periodo_invalido_se_rechaza(texto: str):
    with pytest.raises(ValueError):
        parse_periodos([texto])
