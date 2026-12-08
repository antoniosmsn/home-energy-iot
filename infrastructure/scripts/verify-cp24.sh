#!/usr/bin/env bash
# CP-24 (RNF-05): instalación desde un clon limpio del repositorio con Docker Compose.
# Clona el commit actual en una carpeta temporal, crea un .env con secretos aleatorios y la CA local, levanta los cinco
# servicios y comprueba salud, migraciones, TLS, puertos publicados, rutas de Nginx, una medición de punta a punta y la
# persistencia tras bajar y subir el stack sin borrar volúmenes. Al final elimina el proyecto (CP24_CONSERVAR=1 lo deja).
# Uso: bash infrastructure/scripts/verify-cp24.sh   (requiere Docker, git, openssl, curl y Python 3)
set -euo pipefail
export MSYS_NO_PATHCONV=1

REPO=$(git -C "$(dirname "$0")/../.." rev-parse --show-toplevel)
HTTPS_PORT=${CP24_HTTPS_PORT:-8443}
HTTP_PORT=${CP24_HTTP_PORT:-8081}
PROYECTO=cp24
PY=${PYTHON:-}
if [ -z "$PY" ]; then
  for c in python3 python "$REPO/simulator/.venv/Scripts/python" "$REPO/simulator/.venv/bin/python"; do
    if command -v "$c" >/dev/null 2>&1 && "$c" -c 'import sys; sys.exit(sys.version_info < (3, 10))' 2>/dev/null; then PY=$c; break; fi
  done
fi
[ -n "$PY" ] || { echo "Falta Python 3.10+ (defina PYTHON)"; exit 1; }

DIR=$(mktemp -d)
# Git Bash: ruta mixta (C:/...) que entienden tanto bash como los programas nativos de Windows (git, docker).
if command -v cygpath >/dev/null 2>&1; then DIR=$(cygpath -m "$DIR"); fi
fallos=0
ok()    { echo "  ✔ $*"; }
falla() { echo "  ✘ $*"; fallos=$((fallos + 1)); }
dc()    { docker compose -p "$PROYECTO" "$@"; }
limpiar() {
  if [ "${CP24_CONSERVAR:-0}" != 1 ] && [ -d "$DIR/repo" ]; then (cd "$DIR/repo" && dc down -v --remove-orphans >/dev/null 2>&1 || true); fi
  rm -rf "$DIR"
}
trap limpiar EXIT

echo "1. Clon limpio de $(git -C "$REPO" rev-parse --short HEAD) en $DIR"
git clone -q "$REPO" "$DIR/repo"
cd "$DIR/repo"
[ -f docker-compose.yml ] || { falla "el clon no tiene docker-compose.yml"; exit 1; }

echo "2. .env con secretos aleatorios y CA local"
aleatorio() { openssl rand -base64 "$1" | tr -d '/+=\n' | cut -c1-"$2"; }
sa="Cp24.$(aleatorio 24 20)aA1"
sed -e "s|^SQL_SA_PASSWORD=.*|SQL_SA_PASSWORD=$sa|" -e "s|^SQL_PASSWORD=.*|SQL_PASSWORD=$sa|" \
    -e "s|^MQTT_BACKEND_PASSWORD=.*|MQTT_BACKEND_PASSWORD=$(aleatorio 24 24)|" \
    -e "s|^MQTT_SIMULATOR_PASSWORD=.*|MQTT_SIMULATOR_PASSWORD=$(aleatorio 24 24)|" \
    -e "s|^JWT_KEY=.*|JWT_KEY=$(openssl rand -base64 48 | tr -d '\n')|" \
    -e "s|^ADMIN_PASSWORD=.*|ADMIN_PASSWORD=Admin.$(aleatorio 24 20)|" \
    -e "s|^HTTPS_PORT=.*|HTTPS_PORT=$HTTPS_PORT|" -e "s|^HTTP_PORT=.*|HTTP_PORT=$HTTP_PORT|" .env.example > .env
bash infrastructure/certs/generate-dev-certs.sh >/dev/null 2>&1
CA="$DIR/repo/infrastructure/certs/out/ca.crt"
BASE="https://localhost:$HTTPS_PORT"
# curl de Windows (Schannel) exige consultar la revocación y la CA local no publica CRL: se omite solo esa consulta;
# la cadena se sigue validando contra la CA.
TLS=(--cacert "$CA")
if curl -V | grep -qi schannel; then TLS+=(--ssl-no-revoke); fi

echo "3. docker compose up --build --wait"
dc up -d --build --wait --wait-timeout 600 >/dev/null 2>&1 || { dc ps; dc logs --tail 40 backend; falla "el stack no quedó sano"; exit 1; }
ok "cinco servicios arriba: $(dc ps --services | sort | tr '\n' ' ')"

sql() { dc exec -T sqlserver /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$sa" -d HomeEnergy -h -1 -W -b -Q "SET NOCOUNT ON; $1" | tr -d '\r' | head -1; }
comprobar() {
  echo "4. Comprobaciones ($1)"
  salud=$(curl -fsS "${TLS[@]}" "$BASE/api/v1/health" || true)
  if [[ $salud == *'"sql":"ok"'* && $salud == *'"mqtt":"conectado"'* ]]; then ok "health por HTTPS validado con la CA: $salud"; else falla "health: $salud"; fi
  scripts=$(ls database/migrations/*.sql | wc -l | tr -d ' ')
  filas=$(sql "SELECT COUNT(*) FROM dbo.SchemaVersion")
  if [ "$filas" = "$scripts" ]; then ok "SchemaVersion con $filas de $scripts scripts"; else falla "SchemaVersion $filas ≠ $scripts scripts"; fi
  broker=$(dc exec -T simulator python -c "import socket,ssl; c=ssl.create_default_context(cafile='/certs/ca.crt'); s=c.wrap_socket(socket.create_connection(('mqtt',8883),5),server_hostname='mqtt'); print(s.version())" 2>&1 | tr -d '\r')
  if [[ $broker == TLSv1.* ]]; then ok "broker MQTT con TLS validado por la CA ($broker)"; else falla "TLS del broker: $broker"; fi
  publicados=$(docker ps --filter "label=com.docker.compose.project=$PROYECTO" --format '{{.Label "com.docker.compose.service"}} {{.Ports}}' | grep -- '->' | awk '{print $1}' | sort -u | tr '\n' ' ')
  if [ "$publicados" = "frontend " ]; then ok "solo frontend publica puertos"; else falla "servicios con puertos publicados: $publicados"; fi
  profunda=$(curl -sS "${TLS[@]}" -o "$DIR/descarte" -w '%{http_code} %{content_type}' "$BASE/devices/3" || true)
  if [[ $profunda == "200 text/html"* ]]; then ok "ruta profunda de Angular → index.html ($profunda)"; else falla "ruta profunda: $profunda"; fi
  api404=$(curl -sS "${TLS[@]}" -o "$DIR/descarte" -w '%{http_code} %{content_type}' "$BASE/api/v1/no-existe" || true)
  # Sin token el backend responde 401 (su política por defecto exige sesión) y con token 404; en ambos casos es el
  # problem+json del backend y no el index.html de Angular.
  if [[ $api404 =~ ^40[14]\ application/problem\+json ]]; then ok "API inexistente → respuesta del backend, no la PWA ($api404)"; else falla "API inexistente: $api404"; fi
  # HSTS según HSTS_MAX_AGE del .env: en localhost se deja en 0 para no forzar HTTPS en otros puertos del mismo host
  # (p. ej. el servidor de desarrollo de la PWA en http://localhost:4200).
  hsts_esperado=$(grep -E '^HSTS_MAX_AGE=' .env | cut -d= -f2 || true)
  hsts=$(curl -sS "${TLS[@]}" -o "$DIR/descarte" -D - "$BASE/login" | tr -d '\r' | grep -i '^strict-transport-security:' | cut -d' ' -f2- || true)
  if [ -n "$hsts_esperado" ] && [ "$hsts" = "max-age=$hsts_esperado" ]; then ok "HSTS según el .env ($hsts)"; else falla "HSTS: «$hsts», esperado max-age=${hsts_esperado:-?}"; fi
  # Un archivo estático inexistente es 404 (antes devolvía index.html con 200 y el navegador lo tomaba por JavaScript).
  falta=$(curl -sS "${TLS[@]}" -o "$DIR/descarte" -w '%{http_code}' "$BASE/main-NOEXISTE.js" || true)
  if [ "$falta" = 404 ]; then ok "archivo estático inexistente → 404"; else falla "archivo estático inexistente: $falta"; fi
  # Los archivos con hash se guardan un año (immutable) y viajan comprimidos; index.html no se guarda.
  principal=$(curl -fsS "${TLS[@]}" "$BASE/" | grep -oE 'main-[A-Z0-9]+\.js' | head -1 || true)
  cab=$(curl -sS "${TLS[@]}" -H 'Accept-Encoding: gzip' -o "$DIR/descarte" -D - "$BASE/$principal" | tr -d '\r' | tr 'A-Z' 'a-z' || true)
  if [ -n "$principal" ] && grep -q '^cache-control: public, max-age=31536000, immutable$' <<<"$cab" && grep -q '^content-encoding: gzip$' <<<"$cab"      && grep -q '^content-security-policy:' <<<"$cab"; then ok "$principal: immutable, gzip y encabezados de seguridad"; else falla "caché o compresión de «$principal»: $(grep -E '^(cache-control|content-encoding):' <<<"$cab" | tr '\n' ' ')"; fi
  indice=$(curl -sS "${TLS[@]}" -o "$DIR/descarte" -D - "$BASE/index.html" | tr -d '\r' | grep -i '^cache-control:' || true)
  if [ "${indice,,}" = "cache-control: no-cache" ]; then ok "index.html sin caché"; else falla "index.html: «$indice»"; fi
  redir=$(curl -sS -o "$DIR/descarte" -w '%{http_code} %{redirect_url}' "http://localhost:$HTTP_PORT/devices" || true)
  if [ "$redir" = "301 $BASE/devices" ]; then ok "HTTP solo redirige a HTTPS ($redir)"; else falla "redirección HTTP: $redir"; fi
}

comprobar "primer arranque"
"$PY" "$REPO/infrastructure/scripts/cp24_api.py" "$BASE" "$CA" "$DIR/estado.json" crear || falla "flujo de API"
aplicado=$(sql "SELECT CONVERT(varchar(23), MAX(AplicadoUtc), 126) FROM dbo.SchemaVersion")

echo "5. docker compose down (sin -v) y up: los volúmenes se conservan"
dc down >/dev/null 2>&1
dc up -d --wait --wait-timeout 600 >/dev/null 2>&1 || { falla "el stack no volvió a quedar sano"; exit 1; }
comprobar "tras reiniciar"
"$PY" "$REPO/infrastructure/scripts/cp24_api.py" "$BASE" "$CA" "$DIR/estado.json" persistencia || falla "persistencia de datos"
if [ "$(sql "SELECT CONVERT(varchar(23), MAX(AplicadoUtc), 126) FROM dbo.SchemaVersion")" = "$aplicado" ]; then ok "no se reaplicaron migraciones"; else falla "las migraciones cambiaron tras reiniciar"; fi

echo "6. Recrear solo el backend: Nginx vuelve a resolver su dirección sin reiniciar el frontend"
# Docker suele devolverle la misma IP al contenedor recreado; un contenedor temporal ocupa la anterior para que cambie.
red="${PROYECTO}_web"
ip_de() { docker inspect -f "{{(index .NetworkSettings.Networks \"$red\").IPAddress}}" "$(dc ps -q backend)"; }
ip_antes=$(ip_de)
dc rm -sf backend >/dev/null 2>&1
docker run -d --rm --name "${PROYECTO}-ocupa-ip" --network "$red" --entrypoint sleep "$(dc images -q frontend | head -1)" 600 >/dev/null
dc up -d --no-deps --wait --wait-timeout 300 backend >/dev/null 2>&1 || falla "el backend recreado no quedó sano"
docker rm -f "${PROYECTO}-ocupa-ip" >/dev/null 2>&1 || true
ip_despues=$(ip_de)
if [ "$ip_antes" != "$ip_despues" ]; then ok "el backend cambió de IP ($ip_antes → $ip_despues)"; else falla "el backend conservó la IP $ip_antes: la prueba no aplica"; fi
salud=""
for _ in $(seq 1 15); do
  salud=$(curl -sS "${TLS[@]}" -o "$DIR/descarte" -w '%{http_code}' "$BASE/api/v1/health" || true)
  [ "$salud" = 200 ] && break
  sleep 2
done
if [ "$salud" = 200 ]; then ok "health por Nginx tras recrear el backend"; else falla "health tras recrear el backend: $salud"; fi

echo
if [ "$fallos" -eq 0 ]; then echo "CP-24 aprobado"; else echo "CP-24 con $fallos fallo(s)"; exit 1; fi
