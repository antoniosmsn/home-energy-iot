#!/usr/bin/env bash
# Genera una CA local, el certificado del broker y el de Nginx (HTTPS de la PWA) para el despliegue local.
# Salida en infrastructure/certs/out/ (ignorada por git). Uso: generate-dev-certs.sh [--force]
# Sin --force conserva lo existente y solo crea lo que falte (p. ej. web.crt en una instalación anterior). Un certificado
# de servidor que no esté firmado por la CA vigente o no corresponda a su clave se vuelve a emitir.
set -euo pipefail
cd "$(dirname "$0")"
export MSYS_NO_PATHCONV=1   # Git Bash: no convertir "/CN=..." en rutas de Windows
OUT=out
if [ "${1:-}" = "--force" ]; then rm -f "$OUT"/*.crt "$OUT"/*.key "$OUT"/*.srl; fi
mkdir -p "$OUT"

# Sin la clave de la CA no se puede firmar: se crea una CA nueva y los certificados de servidor se reemiten abajo.
if [ ! -f "$OUT/ca.crt" ] || [ ! -f "$OUT/ca.key" ]; then
  openssl req -x509 -newkey rsa:3072 -sha256 -days 3650 -nodes \
    -keyout "$OUT/ca.key" -out "$OUT/ca.crt" -subj "/CN=home-energy-iot Dev CA" \
    -addext "basicConstraints=critical,CA:TRUE" -addext "keyUsage=critical,keyCertSign,cRLSign"
fi

# emitir <nombre> <CN> <SAN>: certificado de servidor con clave propia, firmado por la CA local.
emitir() {
  local nombre=$1 cn=$2 san=$3
  if [ -f "$OUT/$nombre.crt" ] && [ -f "$OUT/$nombre.key" ]      && openssl verify -CAfile "$OUT/ca.crt" "$OUT/$nombre.crt" >/dev/null 2>&1      && [ "$(openssl x509 -in "$OUT/$nombre.crt" -noout -pubkey)" = "$(openssl pkey -in "$OUT/$nombre.key" -pubout)" ]; then
    return 0
  fi
  openssl req -newkey rsa:2048 -sha256 -nodes -keyout "$OUT/$nombre.key" -out "$OUT/$nombre.csr" -subj "/CN=$cn"
  cat > "$OUT/$nombre.ext" <<EXT
basicConstraints=CA:FALSE
keyUsage=critical,digitalSignature,keyEncipherment
extendedKeyUsage=serverAuth
subjectAltName=$san
EXT
  openssl x509 -req -in "$OUT/$nombre.csr" -CA "$OUT/ca.crt" -CAkey "$OUT/ca.key" -CAcreateserial \
    -days 825 -sha256 -extfile "$OUT/$nombre.ext" -out "$OUT/$nombre.crt"
  rm -f "$OUT/$nombre.csr" "$OUT/$nombre.ext"
}
emitir server mqtt "DNS:localhost,DNS:mqtt,IP:127.0.0.1"   # broker Mosquitto
emitir web localhost "DNS:localhost,IP:127.0.0.1"          # Nginx (https://localhost)

# Mosquitto lee server.key con un usuario no root; el proceso maestro de Nginx lee web.key como root. La clave de la CA
# nunca se monta en un contenedor.
chmod 644 "$OUT"/*.crt "$OUT"/server.key
chmod 600 "$OUT"/web.key "$OUT"/ca.key
echo "Certificados en infrastructure/certs/$OUT"
