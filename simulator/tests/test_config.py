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
    assert not hasattr(c, "potencia_base_w")  # el inventario llega del backend (RF-32)


def test_variables_de_entorno_tienen_prioridad_sobre_env(tmp_path: Path):
    (tmp_path / ".env").write_text("MQTT_HOST=broker\nMQTT_CA_FILE=/ca.crt\n", encoding="utf-8")

    c = load_config(start=tmp_path, environ={"MQTT_HOST": "mqtt"})

    assert c.mqtt_host == "mqtt"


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



def test_modo_de_comandos_para_CP08(tmp_path: Path):
    import pytest
    assert load_config(start=tmp_path, environ={}).sim_comandos == "normal"
    assert load_config(start=tmp_path, environ={"SIM_COMANDOS": "sin_acuse"}).sim_comandos == "sin_acuse"
    with pytest.raises(ValueError):
        load_config(start=tmp_path, environ={"SIM_COMANDOS": "otro"})
