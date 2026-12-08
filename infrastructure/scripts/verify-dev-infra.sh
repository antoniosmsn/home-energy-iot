#!/usr/bin/env bash
# Verifica la infraestructura de desarrollo (docker-compose.dev.yml).
# Uso: bash infrastructure/scripts/verify-dev-infra.sh   (desde la raíz del repo, con .env presente)
set -u
export MSYS_NO_PATHCONV=1   # Git Bash: no convertir rutas de contenedor
cd "$(dirname "$0")/../.."
set -a; . ./.env; set +a
COMPOSE="docker compose -f docker-compose.dev.yml"
CA=infrastructure/certs/out/ca.crt
fallos=0

check() { # nombre, comando...
  local nombre="$1"; shift
  if "$@" >/dev/null 2>&1; then echo "OK   $nombre"; else echo "FAIL $nombre"; fallos=$((fallos+1)); fi
}
not() { ! "$@"; }

sql_select1() {
  $COMPOSE exec -T sqlserver /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$SQL_SA_PASSWORD" -Q "SELECT 1" -b
}

mqtt_sub() { # usuario clave topic -> imprime 1 mensaje o falla a los 5 s
  $COMPOSE exec -T mqtt mosquitto_sub -h localhost -p 8883 --cafile /mosquitto/certs/ca.crt \
    -u "$1" -P "$2" -t "$3" -C 1 -W 5 -q 1
}
mqtt_pub() { # usuario clave topic mensaje
  $COMPOSE exec -T mqtt mosquitto_pub -h localhost -p 8883 --cafile /mosquitto/certs/ca.crt \
    -u "$1" -P "$2" -t "$3" -m "$4" -q 1
}

backend_recibe_de_simulator() {
  local msg="verify-$RANDOM"
  ( sleep 1.5; mqtt_pub "$MQTT_SIMULATOR_USER" "$MQTT_SIMULATOR_PASSWORD" energy/v1/telemetry/1/1 "$msg" ) &
  local out; out=$(mqtt_sub "$MQTT_BACKEND_USER" "$MQTT_BACKEND_PASSWORD" 'energy/v1/telemetry/+/+')
  wait
  [ "$out" = "$msg" ]
}

simulator_no_lee_telemetria() {
  ( sleep 1.5; mqtt_pub "$MQTT_SIMULATOR_USER" "$MQTT_SIMULATOR_PASSWORD" energy/v1/telemetry/1/1 "acl-$RANDOM" ) &
  local out; out=$(mqtt_sub "$MQTT_SIMULATOR_USER" "$MQTT_SIMULATOR_PASSWORD" 'energy/v1/telemetry/#')
  wait
  [ -z "$out" ]
}

anonimo_rechazado() {
  $COMPOSE exec -T mqtt mosquitto_pub -h localhost -p 8883 --cafile /mosquitto/certs/ca.crt \
    -t energy/v1/telemetry/1/1 -m x -q 1
}

tls_con_ca_valida_desde_host() {
  echo | openssl s_client -connect localhost:8883 -servername localhost -CAfile "$CA" -verify_return_error -brief
}
tls_rechazado_con_otra_ca() { # el certificado del broker no debe validar contra una CA ajena
  local otra=infrastructure/certs/out/ca-ajena.tmp.crt
  openssl req -x509 -newkey rsa:2048 -nodes -days 1 -keyout "${otra%.crt}.key" -subj "/CN=CA ajena" -out "$otra" 2>/dev/null
  echo | openssl s_client -connect localhost:8883 -servername localhost -CAfile "$otra" -verify_return_error -brief 2>&1     | grep -q "certificate verify failed"
  local rc=$?; rm -f "$otra" "${otra%.crt}.key"; return $rc
}

check "SQL Server responde SELECT 1"                      sql_select1
check "backend recibe la telemetría que publica simulator" backend_recibe_de_simulator
check "conexión anónima rechazada"                        not anonimo_rechazado
check "ACL: simulator no puede leer telemetría"           simulator_no_lee_telemetria
check "TLS desde el host valida contra la CA local"       tls_con_ca_valida_desde_host
check "TLS con una CA ajena es rechazado"                 tls_rechazado_con_otra_ca

[ "$fallos" -eq 0 ] && echo "Infraestructura OK" || { echo "$fallos chequeo(s) fallaron"; exit 1; }
