# Simulador (Python 3.12)

Simula los sensores del inventario que autoriza el backend (RF-07, RF-08, RF-32; sección XVI-G del paper). Se
conecta con TLS contra la CA local y el usuario `simulator` de la ACL, y cumple los contratos de `contracts/mqtt`:

- Al conectar o reconectar pide la instantánea (`devices/sync/request`, reintentada cada 5 s hasta la respuesta) y
  reconcilia: crea las instancias faltantes, actualiza las revisiones nuevas y detiene las que ya no existen.
- Cada `devices/config` se aplica según su revisión y se acusa en `devices/ack` (`applied`, `ignored` o `error`).
  Las configuraciones que llegan durante la sincronización se aplican después, en orden de revisión.
- Cada dispositivo es una tarea asyncio que publica una muestra cada 5 s: 0 W fuera de sus períodos de uso o si está
  apagado, potencia base ±variación en el escenario normal, el doble en «elevado» y nada en «desconectado». La hora
  local es la de Costa Rica (UTC−6). Si una instancia falla, solo esa se reinicia.
- `simulator/status` se publica retenido cada 5 s; el LWT lo deja en `offline` si el proceso cae.

```bash
cd simulator
py -3.12 -m venv .venv
.venv/Scripts/python -m pip install -e ".[dev]"   # Linux/macOS: .venv/bin/python
.venv/Scripts/python -m pytest
.venv/Scripts/python -m home_energy_sim           # Ctrl+C para detener
```

La configuración se lee de las variables de entorno o del `.env` de la raíz del repositorio (`MQTT_HOST`,
`MQTT_PORT`, `MQTT_SIMULATOR_USER`, `MQTT_SIMULATOR_PASSWORD` y `MQTT_CA_FILE`). Sin dispositivos, el proceso sigue
vivo y publica su estado.
