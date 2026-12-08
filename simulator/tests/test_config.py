"""Configuración desde .env de la raíz del monorepo o variables de entorno."""

from pathlib import Path

from home_energy_sim.config import load_config


def test_lee_env_y_resuelve_la_CA_relativa_a_la_raiz(tmp_path: Path):
    (tmp_path / ".env").write_text(
        "# comentario\nMQTT_HOST=broker\nMQTT_PORT=8883\nMQTT_SIMULATOR_USER=simulator\n"
        "MQTT_SIMULATOR_PASSWORD=\"secreto\"\nMQTT_CA_FILE=infrastructure/certs/out/ca.crt\n"
        "SKELETON_HOGAR_ID=1\nSKELETON_DISPOSITIVO_ID=7\n",
        encoding="utf-8",
    )
    sub = tmp_path / "simulator"
    sub.mkdir()

    c = load_config(start=sub, environ={})

    assert (c.mqtt_host, c.mqtt_port, c.mqtt_user, c.mqtt_password) == ("broker", 8883, "simulator", "secreto")
    assert c.mqtt_ca_file == tmp_path / "infrastructure" / "certs" / "out" / "ca.crt"
    assert (c.hogar_id, c.dispositivo_id) == (1, 7)
    assert c.potencia_base_w == 150


def test_variables_de_entorno_tienen_prioridad_sobre_env(tmp_path: Path):
    (tmp_path / ".env").write_text("MQTT_HOST=broker\nMQTT_CA_FILE=/ca.crt\n", encoding="utf-8")

    c = load_config(start=tmp_path, environ={"MQTT_HOST": "mqtt", "SKELETON_POTENCIA_BASE_W": "1000"})

    assert c.mqtt_host == "mqtt"
    assert c.potencia_base_w == 1000


def test_comillas_simples_se_quitan(tmp_path: Path):
    (tmp_path / ".env").write_text("MQTT_SIMULATOR_PASSWORD='secreto'\n", encoding="utf-8")

    assert load_config(start=tmp_path, environ={}).mqtt_password == "secreto"


def test_CA_relativa_del_entorno_se_resuelve_contra_el_directorio_actual(tmp_path: Path, monkeypatch):
    (tmp_path / ".env").write_text("MQTT_HOST=broker\n", encoding="utf-8")
    actual = tmp_path / "simulator"
    actual.mkdir()
    monkeypatch.chdir(actual)

    c = load_config(start=actual, environ={"MQTT_CA_FILE": "certs/ca.crt"})

    assert c.mqtt_ca_file == actual / "certs" / "ca.crt"


import pytest  # noqa: E402


@pytest.mark.parametrize("base", ["0", "-5", "909091", "abc"])
def test_potencia_base_fuera_del_contrato_se_rechaza(tmp_path: Path, base: str):
    with pytest.raises(ValueError):
        load_config(start=tmp_path, environ={"SKELETON_POTENCIA_BASE_W": base})
