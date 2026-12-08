# Fase 4 — Empaquetado y cierre (v1.0) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Desplegar los cinco servicios con Docker Compose detrás de Nginx con HTTPS, verificar CP-24 desde un clon limpio, cerrar la brecha de RNF-12 al reabrir sin conexión y medir la calidad (Coverlet, ZAP, Lighthouse) para publicar v1.0.

**Architecture:** Imágenes multietapa por componente (`backend/Dockerfile`, `frontend/Dockerfile` con Nginx, `simulator/Dockerfile`); `docker-compose.yml` en la raíz con redes internas y solo el frontend publicado (443 y 80 → 443). La CA local de desarrollo emite un certificado propio para Nginx. La PWA agrega un modo de solo lectura sin sesión, por elección explícita, cuando arranca sin red y existe una copia guardada.

**Tech Stack:** Docker Compose, Nginx estable, mcr.microsoft.com/dotnet (sdk 10 / aspnet 10), node 22, python 3.12-slim, SQL Server 2022 Express, Mosquitto 2, Coverlet (collector de MTP), OWASP ZAP baseline, Lighthouse CLI.

**Spec:** `docs/superpowers/specs/2026-12-07-sistema-iot-monorepo-design.md` (fase 4) y paper XVI-E (despliegue, configuración, inicialización), RNF-05, RNF-12, RNF-13 (indicador de cobertura ≥ 80 %), CP-23, CP-24.

## Global Constraints

- Compose declara cinco servicios: `frontend` (Nginx + Angular compilado), `backend`, `sqlserver`, `mqtt`, `simulator`. Solo `frontend` publica puertos: 443 y 80 (solo redirección a HTTPS). Puertos de desarrollo solo con `docker-compose.dev.yml`.
- `restart: unless-stopped`, comprobaciones de salud y `depends_on` con `condition: service_healthy`; las dependencias no sustituyen la reconexión en ejecución.
- Nginx: HTTPS, `Upgrade`/`Connection` para `/hubs`, proxy de `/api` y `/hubs` al backend, fallback de Angular a `index.html`, sin caché para `ngsw.json`/`index.html`.
- No se desactiva la validación TLS (MQTT con CA; navegador confía en la CA local). No se versionan secretos ni certificados.
- `.env.example` con todas las variables que usa Compose; el backend rechaza los secretos de ejemplo fuera de Development.
- Todo el SQL sigue en SPs con Dapper; migraciones nuevas numeradas (no se editan las aplicadas).
- Commits con `-c user.name="Manuel Alvarado Solano" -c user.email="13395041+antoniosmsn@users.noreply.github.com"`.

## Review Focus

1. Reiniciar el stack (`docker compose restart` / `down` sin `-v` y `up`) conserva cuentas, equipos y mediciones, y no reaplica migraciones.
2. Una recarga en una ruta profunda (`/devices/3`) bajo Nginx devuelve la PWA, no 404; `/api/...` inexistente devuelve el 404 del backend, no `index.html`.
3. SignalR por WSS a través de Nginx entrega `ConsumptionUpdated` (no cae a long polling por falta de `Upgrade`).
4. El modo sin conexión de solo lectura nunca permite acciones ni muestra la copia de otra cuenta, y desaparece al recuperar la red.
5. La cookie de refresco `Secure` funciona detrás del proxy (el backend ve el esquema HTTPS público).

---

### Task 1: Imágenes y Nginx

**Files:** `backend/Dockerfile`, `frontend/Dockerfile`, `infrastructure/nginx/default.conf`, `simulator/Dockerfile`, `.dockerignore` por componente, `infrastructure/certs/generate-dev-certs.sh` (certificado `web`), `backend/src/HomeEnergy.Api/Program.cs` (ForwardedHeaders desde la red interna), prueba `backend/tests/HomeEnergy.IntegrationTests/Api/ApiHostTests.cs`.

- [ ] Prueba: `Esquema_reenviado_por_el_proxy_marca_la_peticion_como_https` (con `X-Forwarded-Proto: https` desde una red de confianza la cookie de refresco se emite y `Request.IsHttps` es verdadero). Ver fallar, implementar `UseForwardedHeaders` (XForwardedFor | XForwardedProto, redes conocidas configurables `Proxy:RedesConocidas`), ver pasar.
- [ ] `generate-dev-certs.sh` emite `web.crt`/`web.key` (SAN `localhost`, `127.0.0.1`) con la misma CA, sin regenerar los existentes.
- [ ] Dockerfiles multietapa; el backend copia `database/migrations` y fija `Database__MigrationsPath`; el usuario del contenedor no es root.
- [ ] `default.conf`: 80 → 301 a HTTPS; 443 con `web.crt`; `/api/` y `/hubs/` al backend con encabezados reenviados y `Upgrade`; `try_files $uri $uri/ /index.html`; encabezados de seguridad (HSTS, `X-Content-Type-Options`, `Referrer-Policy`, CSP compatible con Angular, `frame-ancestors 'none'`).
- [ ] `docker build` de las tres imágenes pasa; `nginx -t` en la imagen pasa. Commit `build(despliegue): imágenes de backend, PWA con Nginx y simulador`.

### Task 2: Compose completo y CP-24

**Files:** `docker-compose.yml`, `.env.example`, `infrastructure/scripts/verify-cp24.sh`, `docs/procedimientos/cp24-instalacion.md`.

- [ ] Escribir primero `verify-cp24.sh` (falla sin Compose): clona el repositorio en una carpeta temporal, crea `.env` con secretos aleatorios, genera la CA, `docker compose up -d --wait`; comprueba (a) `https://localhost/api/v1/health` con `--cacert` responde `sql: ok, mqtt: conectado`; (b) `SchemaVersion` tiene tantas filas como scripts; (c) `openssl s_client` al broker dentro de la red valida con la CA; (d) solo 80 y 443 publicados; (e) registro + alta de equipo por la API y una medición guardada en ≤ 30 s; (f) `docker compose down` (sin `-v`) y `up`: la cuenta inicia sesión, el equipo sigue y no se reaplican migraciones; (g) una ruta profunda devuelve `index.html` y `/api/v1/no-existe` devuelve 404 JSON.
- [ ] `docker-compose.yml` con los cinco servicios y `.env.example` completo (`Mail__MailboxPath`, `Cuenta__PwaUrl`, `TZ`, puertos del proxy).
- [ ] Ejecutar el script hasta verde; documentar resultado real en `cp24-instalacion.md`. Commit `build(despliegue): Compose de cinco servicios y verificación CP-24`.

### Task 3: Reapertura sin conexión (RNF-12)

**Files:** `frontend/src/app/core/offline/*`, `core/auth/guards.ts`, `features/login/*`, `shell/*`; specs correspondientes.

- [ ] Pruebas: en `/login` sin red y con copia guardada aparece «Ver información guardada (solo lectura)»; al elegirla, Inicio y Consumo muestran la copia con «Información guardada · última actualización …» y sin acciones (ni equipos editables, ni control, ni ajustes); sin copia no se ofrece; al volver la red el modo termina y se pide iniciar sesión; un 401 al reconectar o el cierre de sesión borra la copia. Ver fallar, implementar, ver pasar.
- [ ] Commit `feat(pwa): abrir la información guardada sin conexión (RNF-12)`.

### Task 4: Calidad medida

**Files:** `.github/workflows/ci.yml`, `backend/coverage.runsettings` o configuración del collector, `docs/calidad.md`, `infrastructure/nginx/default.conf` (si ZAP lo exige).

- [ ] Cobertura de líneas del dominio (`HomeEnergy.Modules/*/BusinessLogic`, sin repositorios) con unitarias + integración; CI la publica y falla por debajo del 80 %. Si hoy no llega, agregar pruebas antes de fijar el umbral.
- [ ] OWASP ZAP baseline contra el despliegue de Compose; corregir los hallazgos de riesgo medio o alto; registrar el informe.
- [ ] Lighthouse (rendimiento y accesibilidad) contra el despliegue de Compose en `/login` e Inicio; corregir si < 80; registrar los puntajes reales en `docs/calidad.md` y en el procedimiento CP-23.
- [ ] Commit `ci(calidad): cobertura del dominio, ZAP y Lighthouse`.

### Task 5: Documentación y cierre

**Files:** `README.md` (despliegue con Compose), `docs/trazabilidad.md` (RNF-05, RNF-12, CP-24, indicador de cobertura), `docs/hallazgos-del-paper.md`, `docs/procedimientos/rnf14-fiabilidad-24h.md` (estado).

- [ ] Suites completas, E2E de los incrementos 1–3, CP-24 de nuevo desde clon limpio, Codex, commit `docs(cierre): despliegue, trazabilidad y hallazgos v1.0`.
