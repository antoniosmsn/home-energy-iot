# Procedimiento CP-24: instalación desde un clon limpio (RNF-05)

**Requisito (paper).** RNF-05 pide que el sistema se instale y se ejecute con Docker Compose a partir del repositorio,
con la configuración en variables de entorno, sin secretos versionados y con comunicación cifrada entre la PWA, el
backend y el broker. CP-24 (Tabla XVII) lo verifica levantando el despliegue desde un clon limpio y comprobando que
los servicios queden sanos, que las migraciones se apliquen una sola vez y que los datos se conserven al reiniciar.

**Cómo se ejecuta.** El script [`infrastructure/scripts/verify-cp24.sh`](../../infrastructure/scripts/verify-cp24.sh)
automatiza todo el caso, de modo que cualquier persona puede repetirlo con un solo comando:

```bash
bash infrastructure/scripts/verify-cp24.sh   # requiere Docker, git, openssl, curl y Python 3.10+
```

El script hace lo siguiente:

1. Clona el commit actual en una carpeta temporal, de modo que solo usa lo que está versionado.
2. Crea un `.env` a partir de `.env.example` con contraseñas y clave JWT aleatorias, y con los puertos 8443 (HTTPS) y
   8081 (HTTP) para no chocar con otros servicios del equipo.
3. Genera la CA local y los certificados del broker y de Nginx.
4. Ejecuta `docker compose up -d --build --wait`, que construye las tres imágenes propias y espera a que los cinco
   servicios pasen su comprobación de salud.
5. Aplica las comprobaciones de la tabla siguiente.
6. Ejecuta `docker compose down`, sin `-v`, y luego `up`, para repetir las comprobaciones y verificar la persistencia.
7. Recrea solo el backend con otra dirección IP. Un contenedor temporal ocupa la anterior, porque Docker suele
   devolverle la misma. Después comprueba que Nginx lo encuentre sin reiniciar el frontend.
8. Elimina el proyecto y sus volúmenes. Con `CP24_CONSERVAR=1`, en cambio, los deja para inspeccionarlos.

La validación TLS nunca se desactiva: `curl` y Python confían solo en la CA local. En Windows, el `curl` del sistema
usa Schannel, que exige consultar la revocación del certificado. Como la CA de desarrollo no publica una lista de
revocación, el script omite solo esa consulta (`--ssl-no-revoke`) y sigue validando la cadena completa.

| # | Comprobación | Criterio de aprobación |
|---|---|---|
| a | `GET https://localhost:8443/api/v1/health` validado con la CA | `"sql":"ok"` y `"mqtt":"conectado"` |
| b | Filas de `dbo.SchemaVersion` | Igual al número de scripts de `database/migrations` |
| c | Conexión TLS al broker desde la red interna, con la CA | Se negocia TLS 1.2 o superior |
| d | Puertos publicados por el proyecto | Solo los publica `frontend` (443 y 80, aquí 8443 y 8081) |
| e | Registro, inicio de sesión y alta de una refrigeradora por la API | Hay una medición guardada en ≤ 30 s y el hub `/hubs/energy` acepta el cambio a WebSocket (101) a través de Nginx |
| f | `down` sin `-v` y `up` | La misma cuenta inicia sesión, el equipo conserva su lectura y `MAX(AplicadoUtc)` de las migraciones no cambia |
| g | Rutas de Nginx | `/devices/3` devuelve `index.html` (200 `text/html`); `/api/v1/no-existe` devuelve la respuesta del backend (`application/problem+json`), no la PWA; HTTP responde 301 hacia HTTPS |
| h | Encabezado HSTS | `max-age` igual a `HSTS_MAX_AGE` del `.env` (0 en `localhost`) |
| i | Archivos estáticos | Un archivo inexistente (`/main-NOEXISTE.js`) responde 404. El `main-….js` de la PWA llega comprimido con gzip, con `Cache-Control: public, max-age=31536000, immutable` y con la CSP. `index.html` responde `no-cache` |
| j | Backend recreado con otra IP | `GET /api/v1/health` por Nginx vuelve a responder 200 sin reiniciar el frontend |

Sin token, la ruta `/api/v1/no-existe` responde 401 y no 404, porque la política por defecto del backend exige una
sesión antes de resolver la ruta. Lo que interesa comprobar es que Nginx no responde las rutas de la API con
`index.html`, y eso se cumple en ambos casos.

## Resultado

Última ejecución: 8 de diciembre de 2026, sobre el commit `8f074be` (incluye las correcciones menores posteriores a
v1.0: rotación del refresco con margen, Nginx con resolución dinámica del backend, 404 de estáticos, gzip y caché
`immutable`), en Windows 11 con Docker Engine 29.9.3 y Docker Compose 5.7.1:

```text
3. docker compose up --build --wait
  ✔ cinco servicios arriba: backend frontend mqtt simulator sqlserver
4. Comprobaciones (primer arranque)
  ✔ health por HTTPS validado con la CA: {"sql":"ok","mqtt":"conectado",...}
  ✔ SchemaVersion con 30 de 30 scripts
  ✔ broker MQTT con TLS validado por la CA (TLSv1.3)
  ✔ solo frontend publica puertos
  ✔ ruta profunda de Angular → index.html (200 text/html)
  ✔ API inexistente → respuesta del backend, no la PWA (401 application/problem+json)
  ✔ HSTS según el .env (max-age=0)
  ✔ archivo estático inexistente → 404
  ✔ main-SCMRCULP.js: immutable, gzip y encabezados de seguridad
  ✔ index.html sin caché
  ✔ HTTP solo redirige a HTTPS (301 https://localhost:8443/devices)
ok: cuenta, equipo 1 con lectura 2026-12-08T20:18:21.427Z y WebSocket del hub
5. docker compose down (sin -v) y up: los volúmenes se conservan
4. Comprobaciones (tras reiniciar)
  (las mismas once comprobaciones, todas ✔)
ok: la cuenta inicia sesión y el equipo 1 conserva su lectura
  ✔ no se reaplicaron migraciones
6. Recrear solo el backend: Nginx vuelve a resolver su dirección sin reiniciar el frontend
  ✔ el backend cambió de IP (172.21.0.2 → 172.21.0.4)
  ✔ health por Nginx tras recrear el backend

CP-24 aprobado
```

La primera medición llegó dentro del límite de 30 s, que el script controla esperando como máximo ese tiempo.
**Resultado: aprobado.** El caso ya había aprobado sobre `440b6c1`, `6d485da` y `cac28a5` (v1.0); se repitió sobre
`8f074be` porque las correcciones posteriores cambian Nginx y agregan dos migraciones. Antes de corregir Nginx, la
misma versión del script falló en cinco comprobaciones: el archivo inexistente respondía 200, `main-….js` no tenía
caché ni compresión en los dos arranques y, con el backend recreado en otra IP, Nginx respondía 502. Las dos primeras ejecuciones del día fallaron por defectos del script, no del
despliegue: la consulta de revocación con Schannel y el uso de `-o /dev/null` con el `curl` nativo de Windows. Ambos
se corrigieron antes de las ejecuciones aprobadas.

**Límites.** La prueba corre en un solo equipo con certificados de la CA de desarrollo. Antes de un despliegue real
habría que emitir certificados de una CA reconocida y repetir el caso en el servidor de destino.
