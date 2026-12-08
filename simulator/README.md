# Simulador (Python 3.12)

Publica telemetría MQTT v1 (`contracts/mqtt/telemetry.v1.schema.json`) con TLS contra la CA local y el usuario
`simulator` de la ACL. En la fase 0 simula un único dispositivo (el del hogar demo) con una muestra cada 5 s
y potencia base ±10 % (RF-07, RF-08).

```bash
cd simulator
py -3.12 -m venv .venv
.venv/Scripts/python -m pip install -e ".[dev]"   # Linux/macOS: .venv/bin/python
.venv/Scripts/python -m pytest
.venv/Scripts/python -m home_energy_sim           # Ctrl+C para detener
```

La configuración se lee de las variables de entorno o del `.env` de la raíz del repositorio (`MQTT_HOST`,
`MQTT_PORT`, `MQTT_SIMULATOR_USER`, `MQTT_SIMULATOR_PASSWORD`, `MQTT_CA_FILE`, `SKELETON_HOGAR_ID`,
`SKELETON_DISPOSITIVO_ID` y, opcional, `SKELETON_POTENCIA_BASE_W`, 150 W por defecto).
