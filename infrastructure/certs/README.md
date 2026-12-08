# Certificados de desarrollo

`generate-dev-certs.sh` crea en `out/` (ignorado por git) una CA local (`ca.crt`, `ca.key`) y el certificado del
broker (`server.crt`, `server.key`) con SAN `localhost`, `mqtt` y `127.0.0.1`.

El backend y el simulador confían en `out/ca.crt` desde la configuración (`MQTT_CA_FILE`); no hace falta instalar
la CA en el sistema. La validación TLS nunca se desactiva.

Son certificados solo para desarrollo: no se versionan ni se usan fuera de la máquina local.
