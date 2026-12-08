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
- **Despliegue (v1.0):** instalación con Docker Compose detrás de Nginx con HTTPS (ver
  [Producción con Docker Compose](#producción-con-docker-compose)).

## Estado y verificación

El prototipo se construyó en cinco versiones, cada una publicada con su etiqueta en Git y verificada antes de pasar
a la siguiente. La fase 0 (v0.0) armó el esqueleto de punta a punta: una muestra del simulador viaja por MQTT con
TLS, el backend la guarda y la PWA la recibe sin recargar. El incremento 1 (v0.1) agregó la identidad, el hogar y
los equipos. Sus pruebas de punta a punta comprueban el registro, la sesión al recargar, que una cuenta no vea los
equipos de otra (CP-10) y el panel del administrador (CP-18). El incremento 2 (v0.2) incorporó la medición, la
consulta, el modo sin conexión y la simulación acelerada. Se verificó que el sistema se recupera tras reiniciar el
broker (CP-16) y que 1 kW durante 3600 s virtuales da 1 kWh en las cuatro velocidades (CP-19). En la prueba de
carga (CP-12), el p95 de las consultas fue de 8 ms con cinco sesiones y 3 110 400 muestras. El incremento 3 (v0.3)
sumó las decisiones y el control. En diez repeticiones de CP-13, la alerta por límite apareció en la PWA entre 29 y
372 ms, lejos del máximo de 10 s.

La fase de cierre (v1.0) empaquetó el sistema y midió su calidad:

- **Despliegue.** Docker Compose levanta los cinco servicios. Nginx sirve la PWA por HTTPS y enruta `/api` y
  `/hubs` al backend; el simulador, SQL Server y Mosquitto se comunican solo por redes internas.
- **Instalación desde un clon limpio (CP-24): aprobada.** El script `infrastructure/scripts/verify-cp24.sh`
  comprueba salud, migraciones, TLS, puertos publicados, rutas de Nginx, HSTS y el WebSocket del hub por WSS.
  También verifica que los datos se conserven al reiniciar. La última ejecución aprobada fue sobre el commit
  `8f074be` ([resultado](docs/procedimientos/cp24-instalacion.md)).
- **Reapertura sin conexión (RNF-12).** Si no hay red o el servidor no responde, `/login` ofrece «Ver información
  guardada (solo lectura)». El modo muestra solo Inicio y Consumo, sin acciones ni consultas al servidor, y un
  rechazo de la sesión (401) borra la copia (H-032).
- **Calidad medida** ([detalle](docs/calidad.md)):
  - La cobertura de líneas del dominio es de 91,3 %, y la integración continua falla si baja del 80 %.
  - OWASP ZAP no reporta hallazgos de riesgo medio ni alto después de endurecer la CSP.
  - Lighthouse, en emulación móvil, da 100 de rendimiento y 100 de accesibilidad tanto en `/login` como en Inicio
    (en v1.0, Inicio tenía 92 de rendimiento por el desplazamiento de diseño, que se corrigió en v1.0.1).

**Verificación final de v1.0** ([registro](docs/calidad.md#verificación-final-de-v10)). Pasaron las 444 pruebas
del backend, las 81 del simulador y las 144 de la PWA, y la integración continua quedó en verde. De las 12 pruebas
de punta a punta, 11 pasaron en la corrida completa. La que falló, «la sesión se conserva al recargar», coincidió
con el primer arranque del servidor de desarrollo después de limpiar su caché. Al repetir tres veces las pruebas de
ese incremento, pasaron las 12 ejecuciones.

**Correcciones de v1.0.1** ([detalle](docs/calidad.md#correcciones-de-v101)). Después de publicar v1.0 se corrigieron
los problemas menores que había dejado registrados la revisión final. La sesión ya no se pierde si la página se
recarga a mitad de la renovación (H-034). Nginx encuentra el backend aunque se recree con otra dirección, responde
404 a los archivos estáticos que no existen y comprime y guarda en caché los archivos con hash. Inicio ya no desplaza
la lista de equipos mientras carga. También se corrigieron cuatro detalles de horarios, comandos y demostraciones
del incremento 3 (H-035). Con estas correcciones pasaron las 452 pruebas del backend, las 81 del simulador, las 148
de la PWA y las 12 de punta a punta en la primera corrida, y CP-24 volvió a aprobarse.

En la [matriz de trazabilidad](docs/trazabilidad.md), 46 requerimientos figuran como cubiertos y 4 como parciales,
porque dependen de pruebas que no se pueden automatizar:

- **RNF-03, RNF-11 y RNF-12 (CP-23).** Falta la sesión con tres personas externas, la revisión manual de contraste
  y la instalación de la PWA en Chrome de computadora y de Android.
- **RNF-14.** Falta la ejecución continua de 24 h, que requiere un equipo dedicado durante un día.

Ambos procedimientos están listos en [`docs/procedimientos/`](docs/procedimientos/).

## Requisitos

- Docker (Docker Desktop en Windows)
- SDK de .NET 11 (compila `net10.0`) y runtime de ASP.NET Core 10
- Node.js 20.19+ o 22
- Python 3.12
- OpenSSL y Bash (incluidos en Git for Windows)

Los comandos usan Bash (Git Bash en Windows) y se ejecutan desde la raíz del repositorio. Para producción solo
hacen falta Docker, Bash y OpenSSL. La verificación desde un clon limpio (`verify-cp24.sh`) usa además Git, curl y
Python 3.10 o posterior.

### En Windows con PowerShell

La forma más simple es abrir una terminal de Git Bash y copiar los comandos tal como aparecen. Si prefiere
PowerShell, tenga en cuenta tres diferencias:

- **`bash` no es Git Bash.** En PowerShell, `bash` abre `C:\Windows\System32\bash.exe`, el lanzador de WSL, que
  falla con `execvpe(/bin/bash) failed` si no hay una distribución de Linux instalada. Los scripts `.sh` se ejecutan
  llamando a Git Bash por su ruta.
- **`curl` no es curl.** En Windows PowerShell 5.1, `curl` es un alias de `Invoke-WebRequest`; use `curl.exe`.
- **`&&` no existe en Windows PowerShell 5.1.** Separe los comandos con `;` o escríbalos en líneas distintas.

| Bash (Git Bash) | PowerShell |
| --- | --- |
| `cp .env.example .env` | `Copy-Item .env.example .env` |
| `bash infrastructure/certs/generate-dev-certs.sh` | `& "C:\Program Files\Git\bin\bash.exe" infrastructure/certs/generate-dev-certs.sh` |
| `bash infrastructure/scripts/verify-dev-infra.sh` | `& "C:\Program Files\Git\bin\bash.exe" infrastructure/scripts/verify-dev-infra.sh` |
| `bash infrastructure/scripts/verify-cp24.sh` | `& "C:\Program Files\Git\bin\bash.exe" infrastructure/scripts/verify-cp24.sh` |
| `cd frontend && npm ci && npm start` | `cd frontend; npm ci; npm start` |
| `curl --cacert infrastructure/certs/out/ca.crt https://localhost/api/v1/health` | `curl.exe --ssl-no-revoke --cacert infrastructure/certs/out/ca.crt https://localhost/api/v1/health` |

Los comandos de `docker`, `dotnet`, `npm`, `py` y `.venv/Scripts/python` son iguales en ambas terminales.

## Desarrollo local

En desarrollo, solo la infraestructura (SQL Server y Mosquitto) corre en Docker. El backend, el simulador y la PWA
corren directamente en el equipo para poder depurarlos.

### Levantar (primera vez)

1. Crear la configuración y los certificados:

   ```bash
   cp .env.example .env                              # cambie las contraseñas: las de ejemplo son públicas
   bash infrastructure/certs/generate-dev-certs.sh   # CA local y certificados (infrastructure/certs/out/)
   dotnet dev-certs https --trust                    # certificado HTTPS de desarrollo del backend
   ```

   En PowerShell:

   ```powershell
   Copy-Item .env.example .env
   & "C:\Program Files\Git\bin\bash.exe" infrastructure/certs/generate-dev-certs.sh
   dotnet dev-certs https --trust
   ```

2. Levantar la infraestructura y comprobarla:

   ```bash
   docker compose -f docker-compose.dev.yml --env-file .env up -d --wait   # espera a que queden en marcha
   bash infrastructure/scripts/verify-dev-infra.sh   # SQL, TLS, autenticación y ACL del broker
   ```

   En PowerShell:

   ```powershell
   docker compose -f docker-compose.dev.yml --env-file .env up -d --wait
   & "C:\Program Files\Git\bin\bash.exe" infrastructure/scripts/verify-dev-infra.sh
   ```

3. Arrancar la aplicación, con una terminal por componente:

   ```bash
   # Terminal 1, backend: crea la base, aplica las migraciones y la semilla del hogar demo; https://localhost:5001
   dotnet run --project backend/src/HomeEnergy.Api --launch-profile https

   # Terminal 2, simulador: un sensor virtual por equipo registrado, una muestra cada 5 s
   cd simulator
   py -3.12 -m venv .venv                     # Linux/macOS: python3.12 -m venv .venv
   .venv/Scripts/python -m pip install -e ".[dev]"
   .venv/Scripts/python -m home_energy_sim

   # Terminal 3, PWA: http://localhost:4200 (proxy de /api y /hubs al backend)
   cd frontend && npm ci && npm start         # PowerShell 5.1: cd frontend; npm ci; npm start
   ```

4. Comprobar: `https://localhost:5001/api/v1/health` responde `{"sql":"ok","mqtt":"conectado",...}` y la PWA abre
   en `http://localhost:4200`.

Cuentas de desarrollo: el administrador usa `ADMIN_EMAIL` y `ADMIN_PASSWORD` del `.env`, y la cuenta del hogar
demo es `demo@local.test` con `DEMO_PASSWORD`. Los correos de recuperación se escriben en `.mailbox/` (H-002), y
las cuentas nuevas se crean desde `/register`. En Linux o macOS, use `.venv/bin/python` en lugar de
`.venv/Scripts/python`.

### Levantar (las siguientes veces)

La configuración, los certificados, el entorno de Python y las dependencias de Node ya existen. Basta con levantar
la infraestructura y arrancar los tres componentes:

```bash
docker compose -f docker-compose.dev.yml --env-file .env up -d --wait
dotnet run --project backend/src/HomeEnergy.Api --launch-profile https   # terminal 1
cd simulator && .venv/Scripts/python -m home_energy_sim                    # terminal 2
cd frontend && npm start                                                  # terminal 3
```

En PowerShell 5.1, las terminales 2 y 3 son `cd simulator; .venv/Scripts/python -m home_energy_sim` y
`cd frontend; npm start`.

### Detener

1. Detener la PWA, el simulador y el backend con `Ctrl+C` en sus terminales.
2. Bajar la infraestructura. Las bases de datos y los datos del broker se conservan en sus volúmenes:

   ```bash
   docker compose -f docker-compose.dev.yml --env-file .env down
   ```

3. Solo si se quiere empezar de cero, porque **borra la base de desarrollo y los datos del broker**:

   ```bash
   docker compose -f docker-compose.dev.yml --env-file .env down -v
   ```

## Producción con Docker Compose

Compose levanta la PWA (Nginx), el backend, el simulador, SQL Server y Mosquitto con imágenes construidas desde el
repositorio. Solo Nginx publica puertos: 443 para HTTPS y 80, que únicamente redirige a HTTPS. Las migraciones se
aplican solas al arrancar el backend, y los datos viven en volúmenes con nombre. Este despliegue (proyecto
`home-energy`) es independiente del de desarrollo (`home-energy-dev`).

### Levantar

1. Crear la configuración:

   ```bash
   cp .env.example .env                # PowerShell: Copy-Item .env.example .env
   ```

   - Cambie todas las contraseñas y `JWT_KEY`.
   - Mientras `SQL_USER` sea `sa`, `SQL_PASSWORD` debe coincidir con `SQL_SA_PASSWORD`.
   - Fuera de Development, el backend no arranca con la `JWT_KEY` ni con la `ADMIN_PASSWORD` de ejemplo. Las
     contraseñas de ejemplo de SQL y MQTT no se rechazan automáticamente, así que también deben cambiarse.
   - El administrador inicial se crea con `ADMIN_EMAIL` y `ADMIN_PASSWORD`.
   - `HTTPS_PORT` y `HTTP_PORT` cambian los puertos publicados (443 y 80 por defecto).
   - `HSTS_MAX_AGE` vale 0 en `localhost`. Un valor mayor obligaría al navegador a usar HTTPS también en
     `http://localhost:4200` del desarrollo. En un dominio real use 31536000.

2. Generar los certificados:

   ```bash
   bash infrastructure/certs/generate-dev-certs.sh   # CA local y certificados del broker y de Nginx
   ```

   En PowerShell, `bash` abre WSL y falla con `execvpe(/bin/bash) failed`; llame a Git Bash por su ruta:

   ```powershell
   & "C:\Program Files\Git\bin\bash.exe" infrastructure/certs/generate-dev-certs.sh
   ```

   Para que el navegador confíe en la PWA, importe `infrastructure/certs/out/ca.crt` como autoridad de confianza.
   En un servidor real, reemplace `web.crt` y `web.key` por certificados de una autoridad reconocida.

3. Construir las imágenes y levantar los cinco servicios. El comando espera a que todos queden en marcha y a que
   los que tienen comprobación de salud (backend, PWA, SQL Server y Mosquitto) estén sanos:

   ```bash
   docker compose up -d --build --wait
   ```

### Comprobar

```bash
docker compose ps                                  # backend, frontend, sqlserver y mqtt healthy; simulator running
curl --cacert infrastructure/certs/out/ca.crt https://localhost/api/v1/health   # {"sql":"ok","mqtt":"conectado",...}
docker compose logs -f backend                     # registros de un servicio (Ctrl+C para salir)
```

En PowerShell, use `curl.exe` (en Windows PowerShell 5.1, `curl` es un alias de `Invoke-WebRequest`) y agregue
`--ssl-no-revoke`, porque la CA local no publica una lista de revocación:

```powershell
curl.exe --ssl-no-revoke --cacert infrastructure/certs/out/ca.crt https://localhost/api/v1/health
```

La PWA queda en `https://localhost`; si cambió `HTTPS_PORT`, agregue el puerto a la dirección (por ejemplo,
`https://localhost:8443`), también en el comando anterior. Para verificar toda la instalación desde un clon limpio,
ejecute `bash infrastructure/scripts/verify-cp24.sh` (en PowerShell,
`& "C:\Program Files\Git\bin\bash.exe" infrastructure/scripts/verify-cp24.sh`;
[resultado registrado](docs/procedimientos/cp24-instalacion.md)).

### Actualizar a una versión nueva

```bash
git pull
docker compose up -d --build --wait   # reconstruye las imágenes; las migraciones nuevas se aplican al arrancar
```

### Detener

```bash
docker compose stop      # detiene los servicios sin borrar los contenedores; vuelven con «docker compose start»
docker compose down      # elimina los contenedores y las redes; los volúmenes (cuentas, equipos, mediciones) se conservan
```

Solo para desinstalar por completo, porque **borra la base de datos, los datos del broker y el buzón de correos**:

```bash
docker compose down -v
```

## Pruebas

| Suite | Comando | Requiere |
|-------|---------|----------|
| Backend (unitarias e integración) | `dotnet test --solution backend/HomeEnergy.slnx` | Docker (Testcontainers) |
| Simulador | `cd simulator && .venv/Scripts/python -m pytest` | — |
| PWA | `cd frontend && npx ng test --watch=false` | — |
| Punta a punta | `cd tests/e2e && npm ci && npx playwright install chromium && npx playwright test` | Infraestructura de desarrollo arriba y `.env` (incluidas las cuentas); arranca backend, PWA y simulador si no están corriendo |
| Rendimiento (CP-12) | `node tests/load/cp12.mjs` | Infraestructura y backend arriba; ver [`tests/load/README.md`](tests/load/README.md) |
| Instalación (CP-24) | `bash infrastructure/scripts/verify-cp24.sh` | Docker, Git, OpenSSL, curl y Python 3.10+; usa los puertos 8443 y 8081 |

Desde PowerShell, el script de CP-24 se ejecuta con Git Bash por su ruta (ver
[En Windows con PowerShell](#en-windows-con-powershell)) y `&&` se reemplaza por `;`.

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

Procedimientos que requieren personas, dispositivos o un día completo:

- Usabilidad, compatibilidad e instalación (CP-23):
  [`docs/procedimientos/cp23-usabilidad-compatibilidad.md`](docs/procedimientos/cp23-usabilidad-compatibilidad.md).
- Fiabilidad de 24 h (RNF-14):
  [`docs/procedimientos/rnf14-fiabilidad-24h.md`](docs/procedimientos/rnf14-fiabilidad-24h.md).
