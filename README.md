# home-energy-iot

Sistema IoT para el monitoreo inteligente del consumo eléctrico del hogar. Es el prototipo construido a partir
del paper final del curso SC-935 Ingeniería de Software (Universidad Fidélitas, Grupo D, 2026).

El propósito del repositorio es comprobar que el análisis y el diseño del paper alcanzan para construir la
aplicación. El paper es la especificación; cada desviación o vacío está en
[`docs/hallazgos-del-paper.md`](docs/hallazgos-del-paper.md).

- Paper: [`docs/paper/`](docs/paper/)
- Diseño de construcción: [`docs/superpowers/specs/`](docs/superpowers/specs/)
- Planes por fase: [`docs/superpowers/plans/`](docs/superpowers/plans/)
- Trazabilidad requerimiento → prueba: [`docs/trazabilidad.md`](docs/trazabilidad.md)

## Arquitectura

| Componente | Tecnología | Carpeta |
|------------|------------|---------|
| PWA | Angular 21 + Tailwind CSS 4 (H-012) | `frontend/` |
| Backend | ASP.NET Core .NET 10, monolito modular en N capas, Dapper + stored procedures, SignalR | `backend/` |
| Base de datos | SQL Server Express 2022, migraciones numeradas | `database/` |
| Simulador | Python 3.12, asyncio, Paho MQTT | `simulator/` |
| Mensajería | Eclipse Mosquitto (MQTT 5, TLS, ACL) | `infrastructure/mosquitto/` |

## Qué hace (v1.0)

- **Cuenta y equipos (v0.1):** registro con aviso de privacidad, inicio de sesión, recuperación de contraseña,
  alta, edición y baja de equipos, y panel de administración del catálogo y las cuentas.
- **Medición (v0.2):** cada equipo registrado tiene un sensor virtual en el simulador, que se crea, cambia y
  elimina en caliente. El backend integra cada intervalo en kWh y marca «Desconectado» un sensor sin muestras
  durante 15 s.
- **Consulta (v0.2):**
  - *Inicio:* la potencia actual por equipo y del hogar, en tiempo real por SignalR, y la energía de hoy.
  - *Consumo:* el historial diario y mensual con un gráfico accesible y la comparación entre equipos.
  - *Detalle del equipo:* el escenario de simulación (normal, elevado o desconectado).
- **Sin conexión (v0.2):** la PWA muestra la última copia guardada de la cuenta y la marca como tal; al volver la
  conexión la sustituye (H-022). Si se reabre sin red, `/login` ofrece ver esa copia en modo de solo lectura, sin
  sesión ni acciones (v1.0, H-032).
- **Simulación acelerada (v0.2):** demostraciones de hasta seis equipos a 1×, 60×, 360× o 1440× (RF-35), con un
  reloj virtual y datos aislados del consumo normal (H-020).
- **Decisiones y control (v0.3):**
  - *Límites y alertas:* límite diario por equipo con el sugerido de la Tabla I; una sola alerta por equipo y día al
    superarlo, visible en la PWA en 10 s o menos (CP-13), con historial y marca de leída.
  - *Costo y recomendaciones:* tarifa del proveedor con su fuente, costo aproximado del día y del mes en Inicio, y
    las tres reglas de ahorro de RF-22 (H-026, H-027).
  - *Control:* encendido y apagado manual con confirmación del simulador (pendiente, confirmado, rechazado o sin
    respuesta a los 10 s), horarios semanales (H-028), apagado automático al superar el límite con bloqueo hasta que
    la persona confirme el encendido, e historial de órdenes. Los equipos protegidos nunca se apagan a distancia.
  - *Demostraciones:* alertas, órdenes y horarios usan el reloj virtual de la sesión sin tocar el contexto normal
    (H-029).
- **Despliegue (v1.0):** Docker Compose con los cinco servicios. Nginx sirve la PWA por HTTPS y enruta `/api` y
  `/hubs` al backend; el simulador, SQL Server y Mosquitto solo se comunican por redes internas. La instalación se
  verifica desde un clon limpio (CP-24), y calidad medida: cobertura del dominio, OWASP ZAP y Lighthouse ([`docs/calidad.md`](docs/calidad.md)).

## Despliegue con Docker Compose

Levanta la PWA (Nginx), el backend, el simulador, SQL Server y Mosquitto. Solo Nginx publica puertos: 443 para HTTPS
y 80, que solo redirige a HTTPS.

```bash
cp .env.example .env                              # cambie las contraseñas y JWT_KEY (SQL_PASSWORD = SQL_SA_PASSWORD)
bash infrastructure/certs/generate-dev-certs.sh   # CA local y certificados del broker y de Nginx
docker compose up -d --build --wait
```

La PWA queda en `https://localhost`. Para que el navegador confíe en ella, importe
`infrastructure/certs/out/ca.crt` como autoridad de confianza. `HTTPS_PORT` y `HTTP_PORT` del `.env` cambian los
puertos publicados. Mientras `SQL_USER` sea `sa`, `SQL_PASSWORD` debe coincidir con
`SQL_SA_PASSWORD`. Fuera de Development, el backend no arranca con la clave JWT ni con la `ADMIN_PASSWORD` de
ejemplo. Las contraseñas de ejemplo de SQL y MQTT no se rechazan automáticamente, así que también deben cambiarse.
El administrador inicial se toma de `ADMIN_EMAIL` y `ADMIN_PASSWORD`. Los datos viven en volúmenes con nombre, de modo que
`docker compose down` sin `-v` los conserva.

Para comprobar la instalación de punta a punta desde un clon limpio, ejecute
`bash infrastructure/scripts/verify-cp24.sh`. El resultado registrado está en
[`docs/procedimientos/cp24-instalacion.md`](docs/procedimientos/cp24-instalacion.md).

## Requisitos

- Docker (Docker Desktop en Windows)
- SDK de .NET 11 (compila `net10.0`) y runtime de ASP.NET Core 10
- Node.js 20.19+ o 22
- Python 3.12
- OpenSSL y Bash (incluidos en Git for Windows)

## Desarrollo local

En desarrollo solo la infraestructura (SQL Server y Mosquitto) corre en Docker; el backend, el simulador y la
PWA corren directamente para depurarlos con comodidad. Los comandos usan Bash (Git Bash en Windows).

### 1. Configuración y certificados (una sola vez)

```bash
cp .env.example .env                              # cambie las contraseñas: las de ejemplo son públicas
bash infrastructure/certs/generate-dev-certs.sh   # CA local y certificado del broker (infrastructure/certs/out/)
dotnet dev-certs https --trust                    # certificado HTTPS de desarrollo del backend
```

### 2. Infraestructura

```bash
docker compose -f docker-compose.dev.yml --env-file .env up -d --wait   # espera a que estén sanos
bash infrastructure/scripts/verify-dev-infra.sh   # SQL, TLS, autenticación y ACL del broker
```

### 3. Aplicación (una terminal por componente, cada una desde la raíz del repositorio)

```bash
# Backend: crea la base, aplica las migraciones y la semilla del hogar demo; https://localhost:5001
dotnet run --project backend/src/HomeEnergy.Api --launch-profile https

# Simulador: un sensor virtual por equipo registrado (inventario por MQTT), una muestra cada 5 s
cd simulator
py -3.12 -m venv .venv                     # Linux/macOS: python3.12 -m venv .venv
.venv/Scripts/python -m pip install -e ".[dev]"
.venv/Scripts/python -m home_energy_sim

# PWA: http://localhost:4200 (proxy de /api y /hubs al backend)
cd frontend && npm ci && npm start
```

Cuentas de desarrollo: el administrador usa `ADMIN_EMAIL`/`ADMIN_PASSWORD` del `.env` y la cuenta del hogar demo es
`demo@local.test` con `DEMO_PASSWORD`. Los correos de recuperación se escriben en `.mailbox/` (H-002). Las cuentas
nuevas se crean desde `/register`.

`GET https://localhost:5001/api/v1/health` responde `{"sql":"ok","mqtt":"conectado",...}` cuando todo está
arriba. En Linux o macOS, use `.venv/bin/python` en lugar de `.venv/Scripts/python`.

### Pruebas

| Suite | Comando | Requiere |
|-------|---------|----------|
| Backend (unitarias e integración) | `dotnet test --solution backend/HomeEnergy.slnx` | Docker (Testcontainers) |
| Simulador | `cd simulator && .venv/Scripts/python -m pytest` | — |
| PWA | `cd frontend && npx ng test --watch=false` | — |
| Punta a punta | `cd tests/e2e && npm ci && npx playwright install chromium && npx playwright test` | Infraestructura arriba y `.env` (incluidas las cuentas); arranca backend, PWA y simulador si no están corriendo |
| Rendimiento (CP-12) | `node tests/load/cp12.mjs` | Infraestructura y backend arriba; ver [`tests/load/README.md`](tests/load/README.md) |

La integración continua (`.github/workflows/ci.yml`) ejecuta las tres primeras en cada push y falla si la cobertura
de líneas del dominio (`HomeEnergy.Modules/*/BusinessLogic`, unitarias e integración juntas) baja del 80 %
([`docs/calidad.md`](docs/calidad.md)).

Notas sobre las pruebas punta a punta:

- Corren en serie (`workers: 1`) porque comparten el simulador y el broker reales, y la prueba de CP-16 reinicia el
  broker.
- `SQL_DATABASE=<base>` antes del comando usa otra base que la del `.env`, sin tocar la de desarrollo.
- Las pruebas del incremento 3 consultan la base con el `sqlcmd` del contenedor (`SQL_SA_PASSWORD` del `.env`) para
  medir lo que la interfaz no muestra. CP-13 deja sus diez tiempos en `cp13.json`, dentro de la carpeta de salida de
  Playwright.
- Si el repositorio está en una carpeta sincronizada (OneDrive), `--output <carpeta fuera de la sincronización>`
  evita que Playwright falle al borrar `test-results`.
- Procedimientos: instalación desde un clon limpio (CP-24) en
  [`docs/procedimientos/cp24-instalacion.md`](docs/procedimientos/cp24-instalacion.md), fiabilidad de 24 h (RNF-14) en
  [`docs/procedimientos/rnf14-fiabilidad-24h.md`](docs/procedimientos/rnf14-fiabilidad-24h.md), y usabilidad,
  compatibilidad y Lighthouse (CP-23) en
  [`docs/procedimientos/cp23-usabilidad-compatibilidad.md`](docs/procedimientos/cp23-usabilidad-compatibilidad.md).
