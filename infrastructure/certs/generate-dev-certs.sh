#!/usr/bin/env bash
# Genera una CA local y el certificado del broker para desarrollo.
# Salida en infrastructure/certs/out/ (ignorada por git). Uso: generate-dev-certs.sh [--force]
set -euo pipefail
cd "$(dirname "$0")"
export MSYS_NO_PATHCONV=1   # Git Bash: no convertir "/CN=..." en rutas de Windows
OUT=out
if [ -f "$OUT/ca.crt" ] && [ -f "$OUT/server.crt" ] && [ "${1:-}" != "--force" ]; then
  echo "Certificados ya existen en $OUT (use --force para regenerar)"; exit 0
fi
mkdir -p "$OUT"
openssl req -x509 -newkey rsa:3072 -sha256 -days 3650 -nodes \
  -keyout "$OUT/ca.key" -out "$OUT/ca.crt" -subj "/CN=home-energy-iot Dev CA" \
  -addext "basicConstraints=critical,CA:TRUE" -addext "keyUsage=critical,keyCertSign,cRLSign"
openssl req -newkey rsa:2048 -sha256 -nodes \
  -keyout "$OUT/server.key" -out "$OUT/server.csr" -subj "/CN=mqtt"
cat > "$OUT/server.ext" <<EXT
basicConstraints=CA:FALSE
keyUsage=critical,digitalSignature,keyEncipherment
extendedKeyUsage=serverAuth
subjectAltName=DNS:localhost,DNS:mqtt,IP:127.0.0.1
EXT
openssl x509 -req -in "$OUT/server.csr" -CA "$OUT/ca.crt" -CAkey "$OUT/ca.key" -CAcreateserial \
  -days 825 -sha256 -extfile "$OUT/server.ext" -out "$OUT/server.crt"
rm -f "$OUT/server.csr" "$OUT/server.ext"
chmod 644 "$OUT"/*.crt "$OUT"/server.key
echo "Certificados generados en infrastructure/certs/$OUT"
