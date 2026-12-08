# Certificados de desarrollo y del despliegue local

`generate-dev-certs.sh` crea en `out/` (ignorado por git):

| Archivo | Uso |
|---------|-----|
| `ca.crt`, `ca.key` | CA local. Solo `ca.crt` se monta en contenedores; la clave de la CA nunca sale de esta carpeta. |
| `server.crt`, `server.key` | Broker Mosquitto (SAN `localhost`, `mqtt`, `127.0.0.1`). |
| `web.crt`, `web.key` | Nginx del despliegue completo, `https://localhost` (SAN `localhost`, `127.0.0.1`). |

Sin `--force` el script conserva lo existente y solo crea lo que falte.

El backend y el simulador confían en `ca.crt` desde la configuración (`MQTT_CA_FILE`). Para abrir la PWA del
despliegue sin advertencias, importe `out/ca.crt` como autoridad de confianza en el navegador o en el sistema. La
validación TLS nunca se desactiva.

Son certificados solo para el equipo local: no se versionan ni se usan en otros entornos.
