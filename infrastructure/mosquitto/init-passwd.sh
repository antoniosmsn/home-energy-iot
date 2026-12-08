#!/bin/sh
# Crea el archivo de contraseñas a partir de las variables de entorno y arranca Mosquitto.
set -eu
mkdir -p /mosquitto/auth
: > /mosquitto/auth/passwd
mosquitto_passwd -b /mosquitto/auth/passwd "$MQTT_BACKEND_USER" "$MQTT_BACKEND_PASSWORD"
mosquitto_passwd -b /mosquitto/auth/passwd "$MQTT_SIMULATOR_USER" "$MQTT_SIMULATOR_PASSWORD"
chown -R mosquitto:mosquitto /mosquitto/auth
chmod 0700 /mosquitto/auth
chmod 0600 /mosquitto/auth/passwd
exec /docker-entrypoint.sh mosquitto -c /mosquitto/config/mosquitto.conf
